using System.ComponentModel;
using System.Security.Cryptography;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using ModelContextProtocol.Server;

namespace SorteFederation.Builders.Services;

[McpServerToolType]
public sealed class PublishedApplicationMcpTools(
    PublishedApplicationAiService assistant,
    ILogger<PublishedApplicationMcpTools> logger)
{
    [McpServerTool, Description("Lists only the published application data objects and fields the signed-in user is authorized to read. Supply the application ID from the current published application context.")]
    public Task<IReadOnlyList<object>> GetPublishedApplicationDataCatalog(
        Guid applicationId,
        ClaimsPrincipal? user,
        CancellationToken cancellationToken)
    {
        EnsureAuthenticated(user);
        LogCall("get_published_application_data_catalog", applicationId, user!, new { applicationId });
        return assistant.GetMcpCatalog(applicationId, user!, cancellationToken);
    }

    [McpServerTool, Description("Reads a bounded set of records from the current published application. Object and field access, row-level grants, and tenant scope are checked for the signed-in user. This tool is read-only.")]
    public Task<object> QueryPublishedApplicationData(
        Guid applicationId,
        string objectKey,
        IReadOnlyList<string> fieldKeys,
        IReadOnlyList<PublishedUiFilter>? filters,
        int take,
        ClaimsPrincipal? user,
        CancellationToken cancellationToken)
    {
        EnsureAuthenticated(user);
        var safeArguments = new
        {
            applicationId,
            objectKey,
            fieldKeys,
            filters = filters?.Select(filter => new { filter.Field, filter.Operator }).ToArray(),
            take
        };
        LogCall("query_published_application_data", applicationId, user!, safeArguments);
        return assistant.QueryMcpData(applicationId, objectKey, fieldKeys, filters, take, user!, cancellationToken);
    }

    private void LogCall(string tool, Guid applicationId, ClaimsPrincipal user, object arguments)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue("sub") ?? "unknown";
        var serialized = JsonSerializer.Serialize(arguments);
        var argumentHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(serialized)));
        logger.LogInformation("Published-app MCP tool {Tool} called by user {UserId} for application {ApplicationId}; sanitized arguments {@Arguments}; argument hash {ArgumentHash}.",
            tool, userId, applicationId, arguments, argumentHash);
    }

    private static void EnsureAuthenticated(ClaimsPrincipal? user)
    {
        if (user?.Identity?.IsAuthenticated != true)
            throw new UnauthorizedAccessException("A signed-in published-app user is required.");
    }
}
