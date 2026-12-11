using System.Text;

namespace UppaFederation.Builders.Services;

/// <summary>
/// Executes authorized HTTP and REST connectors with tenant isolation, destination validation, credential resolution,
/// response limits, retries, audit logging, and workflow idempotency.
/// </summary>
/// <remarks>Connector requests require HTTPS URLs from configured public hosts and return response bodies only
/// when they remain within the configured size limit.</remarks>
/// <param name="db">The database context used to load connectors and credentials.</param>
/// <param name="clients">The HTTP client factory used to create outbound connector clients.</param>
/// <param name="secrets">The secret resolver used to obtain tenant connector credentials.</param>
/// <param name="audit">The service used to record connector execution audit events.</param>
/// <param name="accessor">The HTTP context accessor used to obtain the current user and request trace identifier.</param>
/// <param name="authorization">The metadata service used to verify connector execution permissions.</param>
/// <param name="configuration">The application configuration containing outbound connector settings.</param>
public sealed class ConnectorExecutionService(BuilderDbContext db, IHttpClientFactory clients, ISecretResolver secrets, AuditService audit, IHttpContextAccessor accessor, BuilderMetadataService authorization, IConfiguration configuration)
{
    private const long MaxResponseBytes = 4 * 1024 * 1024;

    /// <summary>
    /// Host names allowed for connector requests.
    /// </summary>
    private readonly HashSet<string> _allowedHosts = (configuration.GetSection("Builders:Connectors:AllowedHosts").Get<string[]>() ?? [])
        .Where(host => !string.IsNullOrWhiteSpace(host))
        .Select(host => host.Trim().TrimEnd('.'))
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    public Task<IResult> Execute(ExecuteConnectorRequest request, CancellationToken token) =>
        Execute(request, accessor.HttpContext?.User ?? new System.Security.Claims.ClaimsPrincipal(), token);

    /// <summary>
    /// Executes a workflow connector action for an enabled connector in the specified tenant application.
    /// </summary>
    /// <remarks>The operation uses the system administrator role for connector execution.</remarks>
    /// <param name="tenantId">The identifier of the tenant that owns the application and connector.</param>
    /// <param name="applicationId">The identifier of the application containing the workflow.</param>
    /// <param name="connectorId">The identifier of the connector to execute.</param>
    /// <param name="workflowActionId">The workflow action identifier used for idempotent connector delivery.</param>
    /// <param name="payloadJson">The JSON payload sent to the connector.</param>
    /// <param name="token">The cancellation token that can cancel the operation.</param>
    /// <returns>The response body returned by the connector.</returns>
    /// <exception cref="ArgumentException">The workflow action identifier is empty.</exception>
    /// <exception cref="InvalidOperationException">The connector is disabled or does not belong to the specified tenant and application.</exception>
    /// <exception cref="HttpRequestException">The connector returned a non-success HTTP status code.</exception>
    public async Task<string> ExecuteWorkflowAction(Guid tenantId, Guid applicationId, Guid connectorId,
        Guid workflowActionId, string payloadJson, CancellationToken token)
    {
        if (workflowActionId == Guid.Empty)
            throw new ArgumentException("A workflow action id is required for idempotent connector delivery.", nameof(workflowActionId));
        if (!await db.Connectors.AsNoTracking().AnyAsync(connector => connector.Id == connectorId &&
                connector.TenantId == tenantId && connector.ApplicationId == applicationId && connector.Enabled, token))
            throw new InvalidOperationException("Workflow integration must be enabled and belong to the workflow application.");
        var worker = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
            [new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Role, BuilderRoleNames.SystemAdmin)], "workflow-connector-worker"));
        string responseBody = string.Empty;
        var result = await Execute(new ExecuteConnectorRequest(tenantId, connectorId, payloadJson), worker, token,
            workflowActionId.ToString("N"), body => responseBody = body);
        var statusCode = (result as IStatusCodeHttpResult)?.StatusCode ?? StatusCodes.Status500InternalServerError;
        if (statusCode is < 200 or >= 300)
            throw new HttpRequestException($"Workflow connector returned HTTP {statusCode}.");
        return responseBody;
    }

    /// <summary>
    /// Executes an enabled, authorized HTTP or REST connector request.
    /// </summary>
    /// <param name="request">The connector identifier, tenant identifier, and optional JSON payload.</param>
    /// <param name="user">The principal used to authorize and audit the connector execution.</param>
    /// <param name="token">The cancellation token that stops asynchronous operations.</param>
    /// <param name="idempotencyKey">The optional key sent with the outbound request to prevent repeated effects.</param>
    /// <param name="captureResponseBody">The optional callback that receives the response body.</param>
    /// <returns>An HTTP result containing validation failures, authorization failures, or the connector response.</returns>
    /// <exception cref="InvalidOperationException">The connector credential scheme is unsupported.</exception>
    /// <exception cref="HttpRequestException">The connector cannot be reached after the configured attempts.</exception>
    private async Task<IResult> Execute(ExecuteConnectorRequest request,
        System.Security.Claims.ClaimsPrincipal user, CancellationToken token, string? idempotencyKey = null,
        Action<string>? captureResponseBody = null)
    {
        var connector = await db.Connectors.FindAsync([request.ConnectorId], token);

        if (connector is null || connector.TenantId != request.TenantId) return Results.NotFound();

        var applicationId = connector.ApplicationId;
        if (!await authorization.HasPermission(request.TenantId, applicationId, "connector", "execute", user, token))
            return Results.Forbid();

        if (!connector.Enabled) return Results.Problem("Connector is disabled.", statusCode: StatusCodes.Status409Conflict);

        var supportedTypes = new[] { "http", "rest" };
        if (!supportedTypes.Contains(connector.Type.Trim(), StringComparer.OrdinalIgnoreCase))
            return Results.BadRequest($"Connector type '{connector.Type}' is not supported by the installed connector adapters.");

        JsonDocument config;
        try { config = JsonDocument.Parse(connector.ConfigurationJson); }
        catch (JsonException) { return Results.BadRequest("Connector configuration is not valid JSON."); }
        using var parsedConfig = config;
        var configRoot = config.RootElement;
        if (configRoot.ValueKind != JsonValueKind.Object || !configRoot.TryGetProperty("url", out var urlProperty) ||
            urlProperty.ValueKind != JsonValueKind.String || !Uri.TryCreate(urlProperty.GetString(), UriKind.Absolute, out var url))
            return Results.BadRequest("Connector configuration requires a valid absolute url.");

        if (!string.Equals(url.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrEmpty(url.UserInfo) || !string.IsNullOrEmpty(url.Query) || !string.IsNullOrEmpty(url.Fragment))
            return Results.BadRequest("Connector URLs must use HTTPS and must not contain credentials, query strings or fragments.");
        if (!_allowedHosts.Contains(url.IdnHost.TrimEnd('.'))) return Results.BadRequest("Connector host is not present in Builders:Connectors:AllowedHosts.");
        if (!await IsSafeDestination(url, token)) return Results.BadRequest("Connector URL must resolve to a public network address.");

        var method = configRoot.TryGetProperty("method", out var methodProperty)
            ? methodProperty.ValueKind == JsonValueKind.String ? methodProperty.GetString() : null
            : "POST";
        var methodName = string.IsNullOrWhiteSpace(method) ? "POST" : method.Trim().ToUpperInvariant();
        if (methodName is not ("GET" or "POST" or "PUT" or "PATCH" or "DELETE" or "HEAD"))
            return Results.BadRequest("Connector method is invalid or not allowed.");
        var timeoutSeconds = configRoot.TryGetProperty("timeoutSeconds", out var timeoutProperty) &&
            timeoutProperty.ValueKind == JsonValueKind.Number && timeoutProperty.TryGetInt32(out var configuredTimeout) && configuredTimeout is >= 1 and <= 120
                ? configuredTimeout : 30;
        var credential = await db.ConnectorCredentials.AsNoTracking().SingleOrDefaultAsync(x => x.ConnectorId == connector.Id && x.TenantId == request.TenantId && x.Active, token);
        string? secret = null;
        if (credential is not null)
        {
            secret = secrets.ResolveForTenant(request.TenantId, credential.SecretReference);
            if (!string.Equals(credential.Scheme, "bearer", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(credential.Scheme, "api-key", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Unsupported connector credential scheme '{credential.Scheme}'.");
        }

        if (request.PayloadJson is not null && Encoding.UTF8.GetByteCount(request.PayloadJson) > 1_048_576)
            return Results.BadRequest("Connector request payload exceeds the 1 MB limit.");
        string? payload;
        try
        {
            payload = string.IsNullOrWhiteSpace(request.PayloadJson)
                ? null
                : JsonSerializer.Deserialize<JsonElement>(request.PayloadJson).GetRawText();
        }
        catch (JsonException)
        {
            return Results.BadRequest("Connector request payload must be valid JSON.");
        }
        HttpResponseMessage? response = null;
        Exception? lastError = null;
        var maxAttempts = methodName is "GET" or "HEAD" or "PUT" or "DELETE" ? 3 : 1;
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            using var message = new HttpRequestMessage(new HttpMethod(methodName), url);
            if (credential is not null && secret is not null)
            {
                if (string.Equals(credential.Scheme, "bearer", StringComparison.OrdinalIgnoreCase))
                    message.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", secret);
                else
                    message.Headers.TryAddWithoutValidation("X-API-Key", secret);
            }
            // The same durable workflow action keeps this key across outbox retries.
            // Receivers can use it to avoid repeating effects after an ambiguous timeout.
            if (idempotencyKey is not null)
                message.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
            if (payload is not null)
                message.Content = new StringContent(payload, Encoding.UTF8, "application/json");
            try
            {
                var client = clients.CreateClient("builders-public-outbound");
                client.Timeout = TimeSpan.FromSeconds(timeoutSeconds);
                response = await client.SendAsync(message, token);
                if ((int)response.StatusCode < 500 || attempt == maxAttempts) break;
                response.Dispose();
                response = null;
            }
            catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException && !token.IsCancellationRequested)
            {
                lastError = ex;
                if (attempt == maxAttempts) break;
            }
            await Task.Delay(TimeSpan.FromMilliseconds(200 * attempt), token);
        }
        if (response is null)
        {
            await audit.Record(new CreateAuditEventRequest(request.TenantId, "connector.failed", "connector", connector.Id,
                JsonSerializer.Serialize(new { method = methodName, error = lastError?.GetType().Name ?? "NoResponse" })),
                user, accessor.HttpContext?.TraceIdentifier, token);
            throw new HttpRequestException($"Connector execution failed after {maxAttempts} attempt(s).", lastError);
        }

        using var finalResponse = response;
        if (finalResponse.Content.Headers.ContentLength is > MaxResponseBytes)
            return Results.Problem("Connector response exceeds the 4 MB limit.", statusCode: StatusCodes.Status502BadGateway);
        await using var responseStream = await finalResponse.Content.ReadAsStreamAsync(token);
        using var responseBuffer = new MemoryStream();
        var chunk = new byte[81920];
        while (true)
        {
            var count = await responseStream.ReadAsync(chunk, token);
            if (count == 0) break;
            if (responseBuffer.Length + count > MaxResponseBytes)
                return Results.Problem("Connector response exceeds the 4 MB limit.", statusCode: StatusCodes.Status502BadGateway);
            await responseBuffer.WriteAsync(chunk.AsMemory(0, count), token);
        }
        var body = Encoding.UTF8.GetString(responseBuffer.GetBuffer(), 0, (int)responseBuffer.Length);
        captureResponseBody?.Invoke(body);
        await audit.Record(new CreateAuditEventRequest(request.TenantId, "connector.executed", "connector", connector.Id,
            JsonSerializer.Serialize(new { method = methodName, statusCode = (int)finalResponse.StatusCode })),
            user, accessor.HttpContext?.TraceIdentifier, token);
        return Results.Content(body, finalResponse.Content.Headers.ContentType?.ToString() ?? "application/json", statusCode: (int)finalResponse.StatusCode);
    }

    /// <summary>
    /// Determines whether the destination URI resolves to a public address.
    /// </summary>
    /// <param name="url">The destination URI.</param>
    /// <param name="token">The cancellation token.</param>
    /// <returns>true when the destination host has a public address; otherwise, false.</returns>
    private static async Task<bool> IsSafeDestination(Uri url, CancellationToken token)
        => await PublicOutboundSockets.HasPublicAddressAsync(url.IdnHost, token);

}
