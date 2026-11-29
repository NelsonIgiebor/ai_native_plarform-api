using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http.Features;
using SorteFederation.Builders.Data.Enums;

namespace SorteFederation.Builders.Endpoints.Connectors;

/// <summary>Public, HMAC-authenticated ingress for configured application record webhooks.</summary>
public static class IntegrationWebhookEndpoints
{
    private const int MaxBodyBytes = 1_048_576;
    private static readonly TimeSpan MaximumClockSkew = TimeSpan.FromMinutes(5);

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/v1/integration-webhooks/{connectorId:guid}", HandleAsync)
            .AllowAnonymous()
            .RequireRateLimiting("builders-api")
            .WithTags("Integration Webhooks")
            .WithName("ReceiveIntegrationWebhook");
    }

    private static async Task<IResult> HandleAsync(HttpContext context, Guid connectorId,
        BuilderDbContext metadata, ISecretResolver secrets, TenantRecordService records, CancellationToken token)
    {
        var request = context.Request;
        if (request.ContentLength is > MaxBodyBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        var sizeFeature = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (sizeFeature is { IsReadOnly: false }) sizeFeature.MaxRequestBodySize = MaxBodyBytes;

        var deliveryId = request.Headers["X-Webhook-Delivery"].ToString();
        var timestampText = request.Headers["X-Webhook-Timestamp"].ToString();
        var signatureText = request.Headers["X-Webhook-Signature"].ToString();
        if (deliveryId.Length is < 1 or > 200 || deliveryId.Any(char.IsControl) ||
            !long.TryParse(timestampText, NumberStyles.None, CultureInfo.InvariantCulture, out var unixTimestamp) ||
            !signatureText.StartsWith("sha256=", StringComparison.OrdinalIgnoreCase))
            return Results.BadRequest(new { error = "Webhook delivery headers are invalid." });

        DateTimeOffset signedAt;
        try { signedAt = DateTimeOffset.FromUnixTimeSeconds(unixTimestamp); }
        catch (ArgumentOutOfRangeException) { return Results.Unauthorized(); }
        if ((DateTimeOffset.UtcNow - signedAt).Duration() > MaximumClockSkew) return Results.Unauthorized();

        byte[] body;
        await using (var buffer = new MemoryStream())
        {
            var chunk = new byte[16 * 1024];
            int read;
            while ((read = await request.Body.ReadAsync(chunk, token)) > 0)
            {
                if (buffer.Length + read > MaxBodyBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
                await buffer.WriteAsync(chunk.AsMemory(0, read), token);
            }
            body = buffer.ToArray();
        }

        JsonDocument payload;
        try { payload = JsonDocument.Parse(body); }
        catch (JsonException) { return Results.BadRequest(new { error = "Webhook body must be valid JSON." }); }
        using (payload)
            if (payload.RootElement.ValueKind != JsonValueKind.Object)
                return Results.BadRequest(new { error = "Webhook body must be a JSON object matching the configured data object fields." });

        var connector = await metadata.Connectors.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == connectorId && x.Type == "webhook" && x.Enabled && x.RecordState == RecordState.Active, token);
        if (connector is null) return Results.NotFound();
        var tenant = await metadata.Tenants.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x =>
            x.TenantId == connector.TenantId && x.RecordState == RecordState.Active, token);
        var application = await metadata.Applications.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == connector.ApplicationId && x.TenantId == connector.TenantId &&
            x.Status == DefinitionStatus.Published && x.RecordState == RecordState.Active, token);
        if (tenant is null || application is null) return Results.NotFound();

        Guid objectId;
        try
        {
            using var configuration = JsonDocument.Parse(connector.ConfigurationJson);
            if (!configuration.RootElement.TryGetProperty("objectId", out var value) || value.ValueKind != JsonValueKind.String ||
                !Guid.TryParse(value.GetString(), out objectId)) return Results.Problem("Webhook configuration is invalid.", statusCode: 503);
        }
        catch (JsonException) { return Results.Problem("Webhook configuration is invalid.", statusCode: 503); }
        if (!await metadata.Objects.IgnoreQueryFilters().AsNoTracking().AnyAsync(x => x.Id == objectId && x.TenantId == connector.TenantId &&
            x.ApplicationId == connector.ApplicationId && x.Status == DefinitionStatus.Published &&
            x.RecordState == RecordState.Active, token)) return Results.NotFound();

        var credential = await metadata.ConnectorCredentials.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x =>
            x.TenantId == connector.TenantId && x.ConnectorId == connector.Id && x.Active && x.Scheme == "hmac-sha256", token);
        if (credential is null) return Results.Problem("Webhook signing credential is not configured.", statusCode: 503);
        string secret;
        try { secret = secrets.ResolveForTenant(connector.TenantId, credential.SecretReference); }
        catch (InvalidOperationException) { return Results.Problem("Webhook signing secret is unavailable.", statusCode: 503); }

        byte[] suppliedSignature;
        try { suppliedSignature = Convert.FromHexString(signatureText[7..]); }
        catch (FormatException) { return Results.Unauthorized(); }
        var signedContent = new byte[timestampText.Length + 1 + body.Length];
        Encoding.UTF8.GetBytes(timestampText, signedContent);
        signedContent[timestampText.Length] = (byte)'.';
        body.CopyTo(signedContent, timestampText.Length + 1);
        var expectedSignature = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), signedContent);
        if (suppliedSignature.Length != expectedSignature.Length ||
            !CryptographicOperations.FixedTimeEquals(suppliedSignature, expectedSignature)) return Results.Unauthorized();

        // Subsequent scoped Builder services use the authenticated tenant claim to apply their normal query filters.
        // This synthetic identity is established only after this connector's HMAC has been verified.
        context.User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
        [
            new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Role, BuilderRoleNames.SystemAdmin),
            new System.Security.Claims.Claim("tenant_id", connector.TenantId.ToString("D")),
            new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.NameIdentifier, $"webhook:{connector.Id:D}")
        ], "verified-integration-webhook"));

        try
        {
            var record = await records.CreateFromWebhook(connector.TenantId, objectId, connector.Id,
                deliveryId, Encoding.UTF8.GetString(body), token);
            return Results.Accepted(value: new { recordId = record.Id });
        }
        catch (ArgumentException exception) { return Results.BadRequest(new { error = exception.Message }); }
        catch (InvalidOperationException exception)
        {
            return Results.Conflict(new { error = exception.Message });
        }
    }
}
