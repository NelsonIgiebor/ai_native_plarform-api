using System.ComponentModel;
using Microsoft.Extensions.AI;
using UppaFederation.Assistant;

namespace UppaFederation.Builders.Services.Published;

/// <summary>
/// Exposes only the existing permission-checked, read-only published-app query operations to agents.
/// Application and identity values are closed over from the authenticated request, never model arguments.
/// </summary>
public sealed class PublishedApplicationAssistantToolProvider(PublishedApplicationAiService assistant)
    : IAssistantToolProvider
{
    /// <summary>
    /// Creates read-only AI tools for accessing published application data.
    /// </summary>
    /// <param name="context">The assistant request context that supplies the application and principal.</param>
    /// <returns>A list of AI tools for retrieving the published data catalog and querying data; an empty list when the
    /// application identifier is unavailable.</returns>
    public IReadOnlyList<AITool> CreateTools(AssistantRequestContext context)
    {
        if (context.ApplicationId is not Guid applicationId)
            return [];

        var principal = context.Principal;
        var catalog = AIFunctionFactory.Create(
            (CancellationToken cancellationToken) => assistant.GetMcpCatalog(applicationId, principal, cancellationToken),
            new AIFunctionFactoryOptions
            {
                Name = "get_published_application_data_catalog",
                Description = "List the published data objects and fields the signed-in user can read in this application."
            });

        var query = AIFunctionFactory.Create(
            (string objectKey, IReadOnlyList<string> fieldKeys, IReadOnlyList<PublishedUiFilter>? filters,
                int take, CancellationToken cancellationToken) => assistant.QueryMcpData(
                    applicationId, objectKey, fieldKeys, filters, take, principal, cancellationToken),
            new AIFunctionFactoryOptions
            {
                Name = "query_published_application_data",
                Description = "Read a bounded set of records from this application. Object, field, row, and tenant permissions are checked by the server. This tool is read-only."
            });

        return [catalog, query];
    }
}
