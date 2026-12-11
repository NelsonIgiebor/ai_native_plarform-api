
namespace UppaFederation.IntegrationsApi;

/// <summary>
/// Represents the parameters for a connector invocation.
/// </summary>
/// <param name="Parameters">The parameters supplied to the connector.</param>
public sealed record ConnectorInvocation(JsonElement Parameters);

/// <summary>
/// Describes a tenant integration configured for an application.
/// </summary>
/// <param name="Id">The unique identifier of the tenant integration.</param>
/// <param name="TenantId">The identifier of the tenant that owns the integration.</param>
/// <param name="ApplicationId">The identifier of the application using the integration.</param>
/// <param name="Name">The display name of the integration.</param>
/// <param name="ProviderKey">The key identifying the integration provider.</param>
/// <param name="ConfigurationJson">The provider-specific integration configuration encoded as JSON.</param>
public sealed record TenantIntegrationDescriptor(Guid Id, Guid TenantId, Guid ApplicationId, string Name, string ProviderKey, string ConfigurationJson);

/// <summary>
/// Represents the runtime configuration of a tenant integration.
/// </summary>
/// <param name="Id">The unique identifier of the tenant integration runtime.</param>
/// <param name="TenantId">The identifier of the tenant that owns the integration.</param>
/// <param name="ApplicationId">The identifier of the application associated with the integration.</param>
/// <param name="Name">The display name of the tenant integration.</param>
/// <param name="ProviderKey">The key identifying the integration provider.</param>
/// <param name="ConfigurationJson">The JSON configuration for the integration.</param>
/// <param name="UserName">The optional user name used to access the integration.</param>
/// <param name="Password">The optional password used to access the integration.</param>
/// <param name="Token">The optional authentication token used by the integration.</param>
/// <param name="ConnectionString">The optional connection string used to access the integration resource.</param>
/// <param name="DatabaseName">The optional name of the database used by the integration.</param>
public sealed record TenantIntegrationRuntime(Guid Id, Guid TenantId, Guid ApplicationId, string Name, string ProviderKey,
    string ConfigurationJson, string? UserName, string? Password, string? Token, string? ConnectionString, string? DatabaseName);

/// <summary>
/// Represents an error returned by a connector.
/// </summary>
/// <param name="status">The HTTP status code associated with the connector failure.</param>
/// <param name="message">The error message that describes the connector failure.</param>
public sealed class ConnectorFailure(int status, string message) : Exception(message) { public int Status { get; } = status; }

/// <summary>
/// Provides tenant-configured connector discovery and operation invocation.
/// </summary>
/// <param name="clients">Creates HTTP clients and sends connector configuration and operation requests.</param>
/// <param name="logo">Invokes Logo Unity connector operations.</param>
/// <param name="accessor">Provides access to the current HTTP context and authorization information.</param>
/// <param name="providers">Resolves provider keys to connector transport configurations.</param>
public sealed class ConfiguredConnectors(IHttpClientFactory clients, LogoUnityConnector logo, IHttpContextAccessor accessor, ErpConnectorProviderRegistry providers)
{
    /// <summary>
    /// Lists the configured integrations for a tenant and application.
    /// </summary>
    /// <param name="tenant">The unique identifier of the tenant.</param>
    /// <param name="applicationId">The unique identifier of the application.</param>
    /// <param name="ct">A cancellation token that can be used to cancel the asynchronous operation.</param>
    /// <returns>An array containing integration identifiers, names, provider kinds, and operation names.</returns>
    public async Task<object[]> ListAsync(Guid tenant, Guid applicationId, CancellationToken ct)
    {
        var integrations = await GetIntegrationsAsync(tenant, applicationId, ct);
        return integrations.Select(integration =>
        {
            var operations = OperationNames(integration.ConfigurationJson);
            return (object)new { id = integration.Id, name = integration.Name, kind = integration.ProviderKey, operations };
        }).ToArray();
    }

    /// <summary>
    /// Invokes a configured connector operation for a tenant.
    /// </summary>
    /// <param name="tenant">The tenant identifier.</param>
    /// <param name="applicationId">The application identifier.</param>
    /// <param name="actor">The identifier of the actor initiating the invocation.</param>
    /// <param name="connectorId">The connector identifier.</param>
    /// <param name="operationId">The identifier of the connector operation.</param>
    /// <param name="input">The connector operation parameters.</param>
    /// <param name="idempotencyKey">An optional key used to reconcile an ambiguous write outcome.</param>
    /// <param name="ct">A token that cancels the operation.</param>
    /// <returns>The connector operation result.</returns>
    /// <exception cref="ConnectorFailure">Thrown when the invocation or operation parameters are invalid, the connector or operation is unavailable, or
    /// the connector protocol is not registered.</exception>
    public async Task<JsonElement> InvokeAsync(Guid tenant, Guid applicationId, Guid actor, Guid connectorId, string operationId, ConnectorInvocation input, string? idempotencyKey, CancellationToken ct)
    {
        if (connectorId == Guid.Empty || !ValidId(operationId) || input.Parameters.ValueKind != JsonValueKind.Object || input.Parameters.GetRawText().Length > 32768)
            throw new ConnectorFailure(400, "Invalid connector invocation.");

        var integration = await GetIntegrationAsync(tenant, applicationId, connectorId, ct);
        var runtime = BuildProviderConfiguration(integration);
        var connector = runtime.GetSection("Connector");
        var operation = connector.GetSection($"Operations:{operationId}");
        if (!operation.Exists()) throw new ConnectorFailure(404, "Connector operation not found.");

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
                "rest" or "webhook" => await RestAsync(tenant, applicationId, actor, connector, operation, input.Parameters, idempotencyKey, ct),
                "postgresql" => await SqlAsync(tenant, connector, operation, input.Parameters, ct),
                "sqlserver" => await SqlServerAsync(tenant, connector, operation, input.Parameters, ct),
                _ => throw new ConnectorFailure(422, "Connector protocol is not registered.")
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or NpgsqlException or SqlException || ex is OperationCanceledException && !ct.IsCancellationRequested)
        { throw new ConnectorFailure(503, "Connector operation is unavailable. A write outcome may be ambiguous; reconcile using the same idempotency key."); }
    }

    /// <summary>
    /// Retrieves the runtime integration descriptors configured for a tenant and application.
    /// </summary>
    /// <param name="tenant">The tenant identifier.</param>
    /// <param name="applicationId">The application identifier.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The tenant integration descriptors; otherwise an empty array.</returns>
    /// <exception cref="ConnectorFailure">The tenant integration configuration is unavailable or access is not permitted.</exception>
    private async Task<TenantIntegrationDescriptor[]> GetIntegrationsAsync(Guid tenant, Guid applicationId, CancellationToken ct)
    {
        using var request = CreateBuilderRequest($"api/v1/tenant-configurations/tenants/{tenant:D}/integrations/runtime?applicationId={applicationId:D}");
        using var response = await clients.CreateClient("builder-tenant-integrations").SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.Forbidden) throw new ConnectorFailure(403, "Tenant integration access is not permitted.");
        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized) throw new ConnectorFailure(401, "Authentication is required.");
        if (!response.IsSuccessStatusCode) throw new ConnectorFailure(503, "Tenant integration configuration is unavailable.");
        return await response.Content.ReadFromJsonAsync<TenantIntegrationDescriptor[]>(cancellationToken: ct) ?? [];
    }

    /// <summary>
    /// Retrieves the runtime configuration for a tenant integration.
    /// </summary>
    /// <param name="tenant">The unique identifier of the tenant.</param>
    /// <param name="applicationId">The unique identifier of the application.</param>
    /// <param name="integrationId">The unique identifier of the tenant integration.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The tenant integration runtime configuration.</returns>
    /// <exception cref="ConnectorFailure">Thrown when access is forbidden, authentication is required, the integration is not found, the configuration is
    /// unavailable or invalid.</exception>
    private async Task<TenantIntegrationRuntime> GetIntegrationAsync(Guid tenant, Guid applicationId, Guid integrationId, CancellationToken ct)
    {
        using var request = CreateBuilderRequest($"api/v1/tenant-configurations/tenants/{tenant:D}/integrations/{integrationId:D}/runtime?applicationId={applicationId:D}");
        using var response = await clients.CreateClient("builder-tenant-integrations").SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.Forbidden) throw new ConnectorFailure(403, "Tenant integration access is not permitted.");
        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized) throw new ConnectorFailure(401, "Authentication is required.");
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) throw new ConnectorFailure(404, "Tenant integration not found.");
        if (!response.IsSuccessStatusCode) throw new ConnectorFailure(503, "Tenant integration configuration is unavailable.");
        return await response.Content.ReadFromJsonAsync<TenantIntegrationRuntime>(cancellationToken: ct)
            ?? throw new ConnectorFailure(503, "Tenant integration configuration is invalid.");
    }

    /// <summary>
    /// Creates an HTTP GET request for the specified path and adds the current authorization header.
    /// </summary>
    /// <param name="path">The relative or absolute path for the HTTP request.</param>
    /// <returns>An <see cref="HttpRequestMessage"/> configured for the specified path.</returns>
    /// <exception cref="ConnectorFailure">Thrown when the current HTTP request has no authorization header.</exception>
    private HttpRequestMessage CreateBuilderRequest(string path)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (accessor.HttpContext?.Request.Headers.Authorization.ToString() is { Length: > 0 } authorization)
            request.Headers.TryAddWithoutValidation("Authorization", authorization);
        else
        {
            request.Dispose();
            throw new ConnectorFailure(401, "Authentication is required.");
        }
        return request;
    }

    /// <summary>
    /// Builds the configuration root for the tenant integration provider.
    /// </summary>
    /// <param name="integration">The tenant integration runtime containing provider and connection settings.</param>
    /// <returns>A configuration root containing the provider connector settings.</returns>
    /// <exception cref="ConnectorFailure">The provider configuration JSON is not a JSON object.</exception>
    private IConfigurationRoot BuildProviderConfiguration(TenantIntegrationRuntime integration)
    {
        var kind = providers.Resolve(integration.ProviderKey).TransportKey;

        using var document = JsonDocument.Parse(integration.ConfigurationJson);
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new ConnectorFailure(503, "Provider configuration is invalid.");
        var root = new Dictionary<string, object?>
        {
            ["Enabled"] = true,
            ["Kind"] = kind,
            ["BaseAddress"] = integration.DatabaseName,
            ["Username"] = integration.UserName,
            ["Password"] = integration.Password,
            ["BearerToken"] = integration.Token,
            ["ClientSecret"] = integration.Token,
            ["ConnectionString"] = integration.ConnectionString,
            ["Operations"] = GetOperationsElement(document.RootElement),
            ["FirmNo"] = TryGetPropertyIgnoreCase(document.RootElement, "firmNo", out var firmNo) ? firmNo.GetString() : null,
            ["ClientId"] = TryGetPropertyIgnoreCase(document.RootElement, "clientId", out var clientId) ? clientId.GetString() : null,
            ["WritesEnabled"] = TryGetPropertyIgnoreCase(document.RootElement, "writesEnabled", out var writesEnabled) && writesEnabled.ValueKind == JsonValueKind.True
        };
        var json = JsonSerializer.Serialize(new Dictionary<string, object?> { ["Connector"] = root });
        return new ConfigurationBuilder().AddJsonStream(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json))).Build();
    }

    /// <summary>
    /// Gets the names of the operations defined in the provider configuration.
    /// </summary>
    /// <param name="configurationJson">The provider configuration JSON.</param>
    /// <returns>The names of the configured operations.</returns>
    /// <exception cref="ConnectorFailure">The configuration does not define an operations object.</exception>
    private static string[] OperationNames(string configurationJson)
    {
        using var document = JsonDocument.Parse(configurationJson);
        if (!TryGetPropertyIgnoreCase(document.RootElement, "operations", out var operations) || operations.ValueKind != JsonValueKind.Object)
            throw new ConnectorFailure(422, "Provider configuration must define an operations object.");
        return operations.EnumerateObject().Select(operation => operation.Name).ToArray();
    }

    /// <summary>
    /// Gets the operations element from a configuration.
    /// </summary>
    /// <param name="configuration">The JSON configuration to inspect.</param>
    /// <returns>A cloned operations element if present; otherwise, a cloned empty JSON object.</returns>
    private static JsonElement GetOperationsElement(JsonElement configuration)
    {
        if (TryGetPropertyIgnoreCase(configuration, "operations", out var operations)) return operations.Clone();
        using var empty = JsonDocument.Parse("{}");
        return empty.RootElement.Clone();
    }

    /// <summary>
    /// Attempts to find an object property using a case-insensitive name comparison.
    /// </summary>
    /// <remarks>Property names are compared using ordinal case-insensitive matching.</remarks>
    /// <param name="element">The JSON object to search.</param>
    /// <param name="name">The property name to match.</param>
    /// <param name="value">When successful, the matched property's value; otherwise, the default value.</param>
    /// <returns><see langword="true"/> when a matching property is found; otherwise, <see langword="false"/>.</returns>
    private static bool TryGetPropertyIgnoreCase(JsonElement element, string name, out JsonElement value)
    {
        foreach (var property in element.EnumerateObject())
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        value = default;
        return false;
    }

    /// <summary>
    /// Sends a configured connector REST operation and returns its JSON response.
    /// </summary>
    /// <param name="tenant">The tenant identifier.</param>
    /// <param name="actor">The actor identifier.</param>
    /// <param name="connector">The connector configuration section.</param>
    /// <param name="operation">The REST operation configuration section.</param>
    /// <param name="parameters">The operation parameters.</param>
    /// <param name="key">The stable idempotency key for write operations.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The connector response as a JSON element.</returns>
    /// <exception cref="ConnectorFailure">Thrown when the connector configuration or operation parameters are invalid, an idempotency key is invalid, the
    /// connector rejects the operation, or the response exceeds the size limit.</exception>
    private async Task<JsonElement> RestAsync(Guid tenant, Guid applicationId, Guid actor, IConfigurationSection connector, IConfigurationSection operation, JsonElement parameters, string? key, CancellationToken ct)
    {
        if (!Uri.TryCreate(connector["BaseAddress"], UriKind.Absolute, out var root) || root.Scheme != "https" || root.UserInfo.Length > 0 || root.Query.Length > 0 || root.Fragment.Length > 0)
            throw new ConnectorFailure(503, "Connector endpoint is not configured correctly.");

        var method = operation["Method"] ?? "POST";

        if (method is not ("GET" or "POST" or "PUT" or "PATCH" or "DELETE"))
            throw new ConnectorFailure(503, "Connector method is not configured correctly.");

        var path = operation["Path"] ?? throw new ConnectorFailure(503, "Connector operation path is not configured.");
        var body = JsonNode.Parse(parameters.GetRawText())!.AsObject();

        foreach (var parameter in parameters.EnumerateObject())
        {
            var placeholder = "{" + parameter.Name + "}";
            if (!path.Contains(placeholder, StringComparison.Ordinal)) continue;

            if (parameter.Value.ValueKind is not (JsonValueKind.String or JsonValueKind.Number))
                throw new ConnectorFailure(422, "URL path parameters must be strings or numbers.");

            path = path.Replace(placeholder, Uri.EscapeDataString(parameter.Value.ToString()), StringComparison.Ordinal);
            body.Remove(parameter.Name);
        }

        if (path.Contains('{') || path.Contains('}') || !Uri.TryCreate(root, path, out var destination) || destination.Scheme != "https" || destination.Authority != root.Authority || !destination.AbsolutePath.StartsWith(root.AbsolutePath, StringComparison.OrdinalIgnoreCase))
            throw new ConnectorFailure(503, "Connector operation path is invalid.");

        if (method is not "GET" && (key is null || key.Length is < 16 or > 128 || key.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_')))
            throw new ConnectorFailure(400, "Writes require a stable 16–128 character Idempotency-Key.");

        using var request = new HttpRequestMessage(new HttpMethod(method), destination);

        if (method == "GET" && body.Count > 0) throw new ConnectorFailure(422, "GET parameters must be bound in the configured path.");

        if (method != "GET") request.Content = JsonContent.Create(body);

        request.Headers.Add("X-Uppa-Tenant-Id", tenant.ToString()); request.Headers.Add("X-Uppa-Application-Id", applicationId.ToString()); request.Headers.Add("X-Uppa-Actor-Id", actor.ToString());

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

    /// <summary>
    /// Executes a tenant-scoped read-only SQL query and returns the resulting rows.
    /// </summary>
    /// <remarks>Enforces read-only transaction behavior and sets the tenant identifier for row-level
    /// security.</remarks>
    /// <param name="tenant">Identifies the tenant for database access and transaction context.</param>
    /// <param name="connector">Contains the PostgreSQL connection configuration.</param>
    /// <param name="operation">Contains the SQL query configuration.</param>
    /// <param name="parameters">Contains scalar query parameter values.</param>
    /// <param name="ct">Propagates notification that database operations should be canceled.</param>
    /// <returns>A <see cref="T:System.Text.Json.JsonElement"/> containing the query rows.</returns>
    /// <exception cref="ConnectorFailure">Thrown when the connection or query configuration is missing, prohibited SQL is detected, or query parameters
    /// are reserved or invalid.</exception>
    private static async Task<JsonElement> SqlAsync(Guid tenant, IConfigurationSection connector, IConfigurationSection operation, JsonElement parameters, CancellationToken ct)
    {
        var connectionString = connector["ConnectionString"] ?? throw new ConnectorFailure(503, "Connector connection is not configured.");

        var query = operation["Query"] ?? throw new ConnectorFailure(503, "Connector query is not configured.");
        // This connector supports read operations only, under the tenant-specific
        // database account. Its database must enforce tenant access with RLS/views.

        ValidateReadQuery(query, "PG_SLEEP|DBLINK|LO_IMPORT|LO_EXPORT");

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
            if (!ValidId(p.Name) || p.Name.Equals("tenant_id", StringComparison.OrdinalIgnoreCase)) throw new ConnectorFailure(422, "Reserved or invalid query parameter.");
            switch (p.Value.ValueKind)
            {
                case JsonValueKind.String: command.Parameters.AddWithValue(p.Name, p.Value.GetString()!); break;
                case JsonValueKind.Number: command.Parameters.AddWithValue(p.Name, p.Value.GetDecimal()); break;
                case JsonValueKind.True: case JsonValueKind.False: command.Parameters.AddWithValue(p.Name, p.Value.GetBoolean()); break;
                default: throw new ConnectorFailure(422, "SQL parameters must be scalar and non-null.");
            }
        }

        return await ReadRowsAsync(command, ct);
    }

    /// <summary>
    /// Executes a validated read-only SQL Server query for a tenant.
    /// </summary>
    /// <param name="tenant">The tenant identifier used for session context and query parameters.</param>
    /// <param name="connector">The connector configuration containing the SQL Server connection string.</param>
    /// <param name="operation">The operation configuration containing the SQL query.</param>
    /// <param name="parameters">The named scalar parameters to bind to the SQL query.</param>
    /// <param name="ct">The cancellation token for the asynchronous operation.</param>
    /// <returns>A JSON element containing the query result rows.</returns>
    /// <exception cref="ConnectorFailure">Thrown when the connection or query is not configured, the query is unsafe or reserved, or a parameter name is
    /// reserved or invalid.</exception>
    private static async Task<JsonElement> SqlServerAsync(Guid tenant, IConfigurationSection connector, IConfigurationSection operation, JsonElement parameters, CancellationToken ct)
    {
        var rawConnectionString = connector["ConnectionString"] ?? throw new ConnectorFailure(503, "Connector connection is not configured.");
        var query = operation["Query"] ?? throw new ConnectorFailure(503, "Connector query is not configured.");
        ValidateReadQuery(query, "WAITFOR|XP_CMDSHELL|OPENROWSET|OPENDATASOURCE|OPENQUERY");

        var connectionString = new SqlConnectionStringBuilder(rawConnectionString)
        {
            ConnectTimeout = 3,
            ApplicationIntent = ApplicationIntent.ReadOnly
        }.ConnectionString;
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await using (var context = new SqlCommand("EXEC sys.sp_set_session_context @key=N'tenant_id', @value=@tenant_id;", connection, (SqlTransaction)transaction)
        { CommandTimeout = 3 })
        {
            context.Parameters.AddWithValue("@tenant_id", tenant.ToString("D"));
            await context.ExecuteNonQueryAsync(ct);
        }

        await using var command = new SqlCommand(query, connection, (SqlTransaction)transaction) { CommandTimeout = 3 };
        command.Parameters.AddWithValue("@tenant_id", tenant.ToString("D"));
        foreach (var parameter in parameters.EnumerateObject())
        {
            if (!ValidId(parameter.Name) || parameter.Name.Equals("tenant_id", StringComparison.OrdinalIgnoreCase))
                throw new ConnectorFailure(422, "Reserved or invalid query parameter.");
            command.Parameters.AddWithValue("@" + parameter.Name, ScalarValue(parameter.Value));
        }
        return await ReadRowsAsync(command, ct);
    }

    /// <summary>
    /// Validates that a query is a tenant-bound, read-only SELECT or WITH statement.
    /// </summary>
    /// <param name="query">The database query to validate.</param>
    /// <param name="providerBlockedKeywords">The provider-specific keywords that are prohibited in the query.</param>
    /// <exception cref="ConnectorFailure">Thrown when the query exceeds 16,000 characters or is not a tenant-bound, read-only SELECT or WITH statement.</exception>
    private static void ValidateReadQuery(string query, string providerBlockedKeywords)
    {
        var trimmed = query.TrimStart();
        if (!query.Contains("@tenant_id", StringComparison.OrdinalIgnoreCase) || query.Length > 16000 ||
            !(System.Text.RegularExpressions.Regex.IsMatch(trimmed, @"\A(SELECT|WITH)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant)) ||
            query.Contains(';') || query.Contains("--", StringComparison.Ordinal) || query.Contains("/*", StringComparison.Ordinal) ||
            System.Text.RegularExpressions.Regex.IsMatch(query,
                @"\b(INSERT|UPDATE|DELETE|MERGE|DROP|ALTER|CREATE|GRANT|REVOKE|COPY|CALL|DO|EXECUTE|TRUNCATE|EXEC|" + providerBlockedKeywords + @")\b",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant))
            throw new ConnectorFailure(503, "Database operations must be one tenant-bound read-only SELECT or WITH query.");
    }

    /// <summary>
    /// Converts a JSON scalar value to a scalar .NET object.
    /// </summary>
    /// <param name="value">The JSON element to convert.</param>
    /// <returns>The string, decimal, or Boolean value represented by the JSON element.</returns>
    /// <exception cref="ConnectorFailure">Thrown when the JSON element is null or is not a string, number, or Boolean.</exception>
    private static object ScalarValue(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString()!,
        JsonValueKind.Number => value.GetDecimal(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => throw new ConnectorFailure(422, "SQL parameters must be scalar and non-null.")
    };

    /// <summary>
    /// Executes the command and reads its result rows as a JSON element.
    /// </summary>
    /// <param name="command">The database command to execute.</param>
    /// <param name="ct">The cancellation token to observe while executing and reading the command.</param>
    /// <returns>A JSON element containing the command result rows.</returns>
    /// <exception cref="ConnectorFailure">The query returns more than 100 rows or exceeds the 262,144-byte response limit.</exception>
    private static async Task<JsonElement> ReadRowsAsync(System.Data.Common.DbCommand command, CancellationToken ct)
    {
        await using var reader = await command.ExecuteReaderAsync(ct);
        var rows = new List<Dictionary<string, object?>>();
        var size = 0;
        while (await reader.ReadAsync(ct))
        {
            if (rows.Count >= 100) throw new ConnectorFailure(422, "SQL operation must return at most 100 rows.");
            var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < reader.FieldCount; index++)
                row[reader.GetName(index)] = await reader.IsDBNullAsync(index, ct) ? null : reader.GetValue(index);
            size += JsonSerializer.SerializeToUtf8Bytes(row).Length;
            if (size > 262144) throw new ConnectorFailure(422, "SQL response exceeds the limit.");
            rows.Add(row);
        }
        return JsonSerializer.SerializeToElement(rows);
    }

    /// <summary>
    /// Determines whether a string is a valid identifier.
    /// </summary>
    /// <remarks>The identifier must contain at least one character and may contain only ASCII letters, ASCII
    /// digits, and underscores.</remarks>
    /// <param name="value">The string to validate.</param>
    /// <returns><see langword="true"/> if the string is between 1 and 64 ASCII letters, digits, or underscores; otherwise, <see
    /// langword="false"/>.</returns>
    private static bool ValidId(string value) => value.Length is > 0 and <= 64 && value.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

}

/// <summary>
/// Provides endpoint mappings for listing configured connectors and invoking connector operations.
/// </summary>
/// <remarks>Routes require an authenticated Builder application user and derive the tenant identifier from
/// supported identity claims.</remarks>
public static class ConnectorEndpoints
{
    private static readonly AuthorizationPolicy CallerPolicy = new AuthorizationPolicyBuilder(
        JwtBearerDefaults.AuthenticationScheme, "BuilderAppUser").RequireAuthenticatedUser().Build();

    public static void MapConfiguredConnectors(this WebApplication app)
    {
        app.MapGet("/api/v1/connectors/configured", async (Guid applicationId, ConfiguredConnectors connectors, ClaimsPrincipal user, CancellationToken ct) =>
        {
            if (!TryTenantId(user, out var tenantId) || applicationId == Guid.Empty)
                return Results.Forbid();

            try { return Results.Ok(await connectors.ListAsync(tenantId, applicationId, ct)); }
            catch (ConnectorFailure error) { return Results.Problem(statusCode: error.Status, title: error.Message); }
            catch (JsonException) { return Results.Problem(statusCode: 503, title: "Tenant integration configuration is invalid."); }
        })
        .RequireAuthorization(CallerPolicy)
        .WithTags("Connectors");

        app.MapPost("/api/v1/integrations/{connectorId}/{operationId}/invoke", async (
            Guid connectorId,
            string operationId,
            Guid applicationId,
            ConnectorInvocation request,
            ConfiguredConnectors connectors,
            HttpContext http, CancellationToken ct) =>
        {
            try
            {
                if (!TryTenantId(http.User, out var tenantId))
                    return Results.Forbid();

                if (applicationId == Guid.Empty) return Results.BadRequest("applicationId is required.");

                return Results.Ok(await connectors.InvokeAsync(tenantId, applicationId,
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

        }).RequireAuthorization(CallerPolicy).WithMetadata(new OperationBudget("connector-invoke", 30)).WithTags("Integrations");
    }

    /// <summary>
    /// Attempts to retrieve a non-empty tenant identifier from the supported claims.
    /// </summary>
    /// <param name="user">The claims principal containing tenant or company identifier claims.</param>
    /// <param name="tenantId">When this method returns, contains the first valid tenant identifier found; otherwise, Guid.Empty.</param>
    /// <returns>true if a valid tenant identifier is found; otherwise, false.</returns>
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
