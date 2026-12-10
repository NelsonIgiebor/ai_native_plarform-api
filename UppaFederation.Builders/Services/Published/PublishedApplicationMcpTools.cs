using System.ComponentModel;
using ModelContextProtocol.Server;

namespace UppaFederation.Builders.Services.Published;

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

    /// <summary>
    /// Logs a published-app MCP tool call with the user, application, sanitized arguments, and argument hash.
    /// </summary>
    /// <remarks>Uses the user's name identifier claim or subject claim; defaults to "unknown" when neither is
    /// available.</remarks>
    /// <param name="tool">The name of the MCP tool that was called.</param>
    /// <param name="applicationId">The identifier of the published application.</param>
    /// <param name="user">The principal that called the MCP tool.</param>
    /// <param name="arguments">The arguments supplied to the MCP tool.</param>
    private void LogCall(string tool, Guid applicationId, ClaimsPrincipal user, object arguments)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue("sub") ?? "unknown";
        var serialized = JsonSerializer.Serialize(arguments);
        var argumentHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(serialized)));
        logger.LogInformation("Published-app MCP tool {Tool} called by user {UserId} for application {ApplicationId}; sanitized arguments {@Arguments}; argument hash {ArgumentHash}.",
            tool, userId, applicationId, arguments, argumentHash);
    }

    /// <summary>
    /// Ensures that a published-app user is signed in.
    /// </summary>
    /// <param name="user">The principal representing the published-app user.</param>
    /// <exception cref="UnauthorizedAccessException">The principal is null or not authenticated.</exception>
    private static void EnsureAuthenticated(ClaimsPrincipal? user)
    {
        if (user?.Identity?.IsAuthenticated != true)
            throw new UnauthorizedAccessException("A signed-in published-app user is required.");
    }
}
