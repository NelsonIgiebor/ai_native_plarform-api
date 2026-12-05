using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SorteFederation.Builders.Data.Enums;
using SorteFederation.Builders.Services;

namespace SorteFederation.Builders.Endpoints.Workflow;

public sealed record SimulateWorkflowRequest(Guid TenantId, string RecordDataJson,
    Dictionary<string, string>? ApprovalOutcomes = null, string? DefinitionJson = null);

public sealed class WorkflowSimulationEndpoints : IAppEndPoints
{
    public void MapEndpoint(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/applications/{applicationId:guid}/workflows/{workflowId:guid}/simulate", async (
            Guid applicationId, Guid workflowId, SimulateWorkflowRequest request, ClaimsPrincipal user,
            BuilderDbContext db, BuilderMetadataService metadata, CancellationToken token) =>
        {
            if (request.TenantId == Guid.Empty || string.IsNullOrWhiteSpace(request.RecordDataJson) ||
                request.RecordDataJson.Length > 1_000_000 || request.ApprovalOutcomes?.Count > 100 ||
                (request.DefinitionJson is { Length: > 1_000_000 }))
                return Results.BadRequest(new { error = "Provide a tenant, sample JSON object and workflow definition up to 1 MB each, and no more than 100 approval decisions." });

            var application = await db.Applications.AsNoTracking().SingleOrDefaultAsync(x =>
                x.Id == applicationId && x.TenantId == request.TenantId && x.RecordState == RecordState.Active, token);
            if (application is null) return Results.NotFound();
            if (!ApplicationEditingPolicy.CanEdit(user, application)) return Results.Forbid();

            var workflow = await db.Workflows.AsNoTracking().SingleOrDefaultAsync(x =>
                x.Id == workflowId && x.ApplicationId == applicationId && x.TenantId == request.TenantId, token);
            if (workflow is null) return Results.NotFound();
            if (workflow.Status is not (DefinitionStatus.Draft or DefinitionStatus.Published))
                return Results.Conflict(new { error = "Only draft or published workflows can be simulated." });

            try
            {
                var definitionJson = request.DefinitionJson ?? workflow.DefinitionJson;
                using (var definition = JsonDocument.Parse(definitionJson))
                {
                    if (definition.RootElement.TryGetProperty("designOnly", out var designOnly) && designOnly.ValueKind == JsonValueKind.True)
                        return Results.Conflict(new { error = "Design-only workflow templates cannot be simulated." });
                }
                var bindingErrors = await metadata.ValidateWorkflowBindingsAsync(request.TenantId,
                    applicationId, workflow.Name, definitionJson, token);
                if (bindingErrors.Count > 0)
                    return Results.UnprocessableEntity(new
                    {
                        error = "The workflow references data fields, connectors, or assignees that are not available in this application.",
                        errors = bindingErrors
                    });
                var graph = WorkflowGraphInterpreter.Parse(definitionJson);
                return Results.Ok(graph.Simulate(request.RecordDataJson, request.ApprovalOutcomes));
            }
            catch (JsonException)
            {
                return Results.UnprocessableEntity(new { error = "Sample data and workflow definition must contain valid JSON." });
            }
            catch (ArgumentException exception)
            {
                return Results.UnprocessableEntity(new { error = exception.Message });
            }
            catch (InvalidOperationException exception)
            {
                return Results.UnprocessableEntity(new { error = exception.Message });
            }
        }).RequireAuthorization().WithTags("Workflow Runtime");
    }
}
