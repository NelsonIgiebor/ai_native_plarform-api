using Npgsql;
using SorteFederation.ApiDefaults;
using System.Data;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;

namespace SorteFederation.IntegrationsApi;

public sealed record ConnectorInvocation(JsonElement Parameters);

public sealed class ConnectorFailure(int status, string message) : Exception(message) { public int Status { get; } = status; }

public sealed class ConfiguredConnectors(IConfiguration config, IHttpClientFactory clients, LogoUnityConnector logo)
{
    private IConfigurationSection Tenant(Guid tenant) => config.GetSection($"Connectors:Tenants:{tenant:D}");

    public object[] List(Guid tenant) => Tenant(tenant).GetChildren().Where(x => x.GetValue("Enabled", false)).Select(x => (object)new { id = x.Key, kind = x["Kind"], operations = x.GetSection("Operations").GetChildren().Select(o => o.Key).ToArray() }).ToArray();

    public async Task<JsonElement> InvokeAsync(Guid tenant, Guid actor, string connectorId, string operationId, ConnectorInvocation input, string? idempotencyKey, CancellationToken ct)
    {
        if (!ValidId(connectorId) || !ValidId(operationId) || input.Parameters.ValueKind != JsonValueKind.Object || input.Parameters.GetRawText().Length > 32768)
            throw new ConnectorFailure(400, "Invalid connector invocation.");

        var connector = Tenant(tenant).GetSection(connectorId); var operation = connector.GetSection($"Operations:{operationId}");

        if (!connector.GetValue("Enabled", false) || !operation.Exists())
            throw new ConnectorFailure(404, "Connector operation not found.");

        var names = input.Parameters.EnumerateObject().Select(x => x.Name).ToArray();

        var expected = operation.GetSection("Parameters").Get<string[]>() ?? [];

        if (names.Length != names.Distinct().Count() || !names.ToHashSet(StringComparer.Ordinal).SetEquals(expected))
            throw new ConnectorFailure(422, "Provide exactly the operation's declared parameters.");

        try
        {
            return connector["Kind"]
                switch
            {
                "logo" or "logo_unity" => await logo.InvokeAsync(tenant, connector, operation, input.Parameters, idempotencyKey, ct),
                "rest" or "webhook" => await RestAsync(tenant, actor, connector, operation, input.Parameters, idempotencyKey, ct),
                "postgresql" => await SqlAsync(tenant, connector, operation, input.Parameters, ct),
                _ => throw new ConnectorFailure(422, "Connector protocol is not registered.")
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or NpgsqlException || ex is OperationCanceledException && !ct.IsCancellationRequested)
        { throw new ConnectorFailure(503, "Connector operation is unavailable. A write outcome may be ambiguous; reconcile using the same idempotency key."); }
    }

    private async Task<JsonElement> RestAsync(Guid tenant, Guid actor, IConfigurationSection connector, IConfigurationSection operation, JsonElement parameters, string? key, CancellationToken ct)
    {
        if (!Uri.TryCreate(connector["BaseAddress"], UriKind.Absolute, out var root) || root.Scheme != "https" || root.UserInfo.Length > 0 || !Uri.TryCreate(root, operation["Path"], out var destination) || destination.Scheme != "https" || destination.Authority != root.Authority)
            throw new ConnectorFailure(503, "Connector endpoint is not configured correctly.");

        var method = operation["Method"] ?? "POST";

        if (method is not ("GET" or "POST" or "PUT" or "PATCH" or "DELETE"))
            throw new ConnectorFailure(503, "Connector method is not configured correctly.");

        if (method is not "GET" && (key is null || key.Length is < 16 or > 128 || key.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_')))
            throw new ConnectorFailure(400, "Writes require a stable 16–128 character Idempotency-Key.");

        using var request = new HttpRequestMessage(new HttpMethod(method), destination);

        if (method == "GET" && parameters.EnumerateObject().Any()) throw new ConnectorFailure(422, "GET operation parameters must be empty; configure a named read operation.");

        if (method != "GET") request.Content = JsonContent.Create(parameters);

        request.Headers.Add("X-Sorte-Tenant-Id", tenant.ToString()); request.Headers.Add("X-Sorte-Actor-Id", actor.ToString());

        if (method != "GET") request.Headers.TryAddWithoutValidation("Idempotency-Key", $"{tenant:N}-{connector.Key}-{operation.Key}-{key}");

        if (connector["BearerToken"] is { Length: > 0 } token) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await clients.CreateClient("configured-connectors").SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);

        if (!response.IsSuccessStatusCode) throw new ConnectorFailure(response.StatusCode == System.Net.HttpStatusCode.TooManyRequests ? 429 : 502, "Connector rejected the operation.");

        if (response.StatusCode == System.Net.HttpStatusCode.NoContent)
            return JsonSerializer.SerializeToElement(new { accepted = true });

        using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        var bytes = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(bytes, ct)) > 0)
        {
            if (buffer.Length + read > 262144)
                throw new ConnectorFailure(502, "Connector response exceeds the limit.");
            buffer.Write(bytes, 0, read);
        }

        using var json = JsonDocument.Parse(buffer.GetBuffer().AsMemory(0, (int)buffer.Length), new JsonDocumentOptions { MaxDepth = 32 });

        return json.RootElement.Clone();
    }

    private static async Task<JsonElement> SqlAsync(Guid tenant, IConfigurationSection connector, IConfigurationSection operation, JsonElement parameters, CancellationToken ct)
    {
        var connectionString = connector["ConnectionString"] ?? throw new ConnectorFailure(503, "Connector connection is not configured.");

        var query = operation["Query"] ?? throw new ConnectorFailure(503, "Connector query is not configured.");
        // This connector supports read operations only, under the tenant-specific
        // database account. Its database must enforce tenant access with RLS/views.

        if (!query.Contains("@tenant_id", StringComparison.Ordinal) || query.Length > 16000)
            throw new ConnectorFailure(503, "Connector query must bind the authenticated tenant.");

        await using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Timeout = 3, CommandTimeout = 3 }.ConnectionString); await connection.OpenAsync(ct);

        await using var tx = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);

        await using (var setup = new NpgsqlCommand("SET TRANSACTION READ ONLY", connection, tx))
            await setup.ExecuteNonQueryAsync(ct);

        await using (
            var context = new NpgsqlCommand("SELECT set_config('app.tenant_id',@tenant,true)", connection, tx))
        {
            context.Parameters.AddWithValue("tenant", tenant.ToString()); await context.ExecuteNonQueryAsync(ct);
        }

        await using var command = new NpgsqlCommand(query, connection, tx) { CommandTimeout = 3 }; command.Parameters.AddWithValue("tenant_id", tenant);

        foreach (var p in parameters.EnumerateObject())
        {
            if (!ValidId(p.Name) || p.Name == "tenant_id") throw new ConnectorFailure(422, "Reserved or invalid query parameter.");
            switch (p.Value.ValueKind)
            {
                case JsonValueKind.String: command.Parameters.AddWithValue(p.Name, p.Value.GetString()!); break;
                case JsonValueKind.Number: command.Parameters.AddWithValue(p.Name, p.Value.GetDecimal()); break;
                case JsonValueKind.True: case JsonValueKind.False: command.Parameters.AddWithValue(p.Name, p.Value.GetBoolean()); break;
                default: throw new ConnectorFailure(422, "SQL parameters must be scalar and non-null.");
            }
        }

        await using var reader = await command.ExecuteReaderAsync(ct); var rows = new List<Dictionary<string, object?>>(); var size = 0;

        while (await reader.ReadAsync(ct))
        {
            if (rows.Count >= 100) throw new ConnectorFailure(422, "SQL operation must return at most 100 rows.");
            var row = new Dictionary<string, object?>();
            for (var i = 0; i < reader.FieldCount; i++) row[reader.GetName(i)] =
                    await reader.IsDBNullAsync(i, ct) ? null : reader.GetValue(i);

            size += JsonSerializer.SerializeToUtf8Bytes(row).Length;
            if (size > 262144)
                throw new ConnectorFailure(422, "SQL response exceeds the limit."); rows.Add(row);
        }
        return JsonSerializer.SerializeToElement(rows);
    }

    private static bool ValidId(string value) => value.Length is > 0 and <= 64 && value.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');
}

public static class ConnectorEndpoints
{
    public static void MapConfiguredConnectors(this WebApplication app)
    {
        app.MapGet("/api/v1/connectors/configured", (ConfiguredConnectors connectors, ClaimsPrincipal user) =>
        {
            if (!TryTenantId(user, out var tenantId))
                return Results.Forbid();

            return Results.Ok(connectors.List(tenantId));
        })
        .RequireServicePermission("integrations.manage", tenantRequired: true)
        .WithTags("Connectors");

        app.MapPost("/api/v1/integrations/{connectorId}/{operationId}/invoke", async (
            string connectorId,
            string operationId,
            ConnectorInvocation request,
            ConfiguredConnectors connectors,
            HttpContext http, CancellationToken ct) =>
        {
            try
            {
                if (!TryTenantId(http.User, out var tenantId))
                    return Results.Forbid();

                return Results.Ok(
                    await connectors.InvokeAsync(tenantId,
                    http.User.UserId(), connectorId, operationId, request, http.Request.Headers["Idempotency-Key"], ct));
            }

            catch (ConnectorFailure ex)
            {
                return Results.Problem(statusCode: ex.Status, title: ex.Message);
            }

            catch (JsonException)
            {
                return Results.Problem(statusCode: 502, title: "Connector returned invalid JSON.");
            }

        }).RequireServicePermission("integrations.execute", tenantRequired: true).WithMetadata(new OperationBudget("connector-invoke", 30)).WithTags("Integrations");
    }

    private static bool TryTenantId(ClaimsPrincipal user, out Guid tenantId)
    {
        foreach (var claimType in new[] { "tenant_id", "tenantId", "company_id", "companyId" })
        {
            if (Guid.TryParse(user.FindFirstValue(claimType), out tenantId) && tenantId != Guid.Empty)
                return true;
        }

        tenantId = Guid.Empty;
        return false;
    }
}
