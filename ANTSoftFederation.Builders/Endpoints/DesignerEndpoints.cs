 
namespace SorteFederation.Builders.Endpoints;
public sealed class DesignerEndpoints : SorteFederation.Shared.EndPoints.IAppEndPoints
{
    public void MapEndpoint(IEndpointRouteBuilder endpoints) => MapDesignerEndpoints(endpoints);

public static IEndpointRouteBuilder MapDesignerEndpoints(IEndpointRouteBuilder e)
    {
        e.MapGet("/designer/applications/{applicationId:guid}", async (Guid applicationId, Guid tenantId, FormDesignerService service, CancellationToken token) =>
            await service.GetApplication(tenantId, applicationId, token) is { } app ? Results.Ok(app) : Results.NotFound())
            .RequireAuthorization().WithName("GetBuilderDesignerApplication").WithTags("Designer");
        e.MapGet("/applications/{applicationId:guid}/dashboards", async (Guid applicationId, Guid tenantId,
            ClaimsPrincipal user, BuilderDbContext db, CancellationToken token) =>
        {
            var app = await db.Applications.AsNoTracking().SingleOrDefaultAsync(x =>
                x.Id == applicationId && x.TenantId == tenantId, token);
            if (app is null) return Results.NotFound();
            if (!ApplicationEditingPolicy.CanView(user, app)) return Results.Forbid();
            var dashboards = await db.Dashboards.AsNoTracking().Where(x =>
                x.ApplicationId == applicationId && x.TenantId == tenantId)
                .OrderBy(x => x.Name).Select(x => new { x.Id, x.TenantId, x.ApplicationId, x.Key, x.Name, x.LayoutJson })
                .ToListAsync(token);
            return Results.Ok(dashboards);
        }).RequireAuthorization().WithTags("Designer");
        e.MapPut("/designer/draft", async (SaveDesignerDraftRequest request, FormDesignerService service, CancellationToken token) =>
        {
            try { return Results.Ok(await service.SaveDraft(request, token)); }
            catch (FormBlockNotFoundException ex) { return Results.Conflict(new { message = ex.Message }); }
        })
            .RequireAuthorization().WithName("SaveBuilderDesignerDraft").WithTags("Designer");
        e.MapPost("/workflow-transitions", (CreateWorkflowTransitionRequest r, PlatformRuntimeService s, CancellationToken t)=>s.AddTransition(r,t)).RequireAuthorization().WithTags("Designer");
        e.MapPost("/reports", (CreateReportRequest r, PlatformRuntimeService s, CancellationToken t)=>s.AddReport(r,t)).RequireAuthorization().WithTags("Designer");
        e.MapPost("/dashboards", (CreateDashboardRequest r, ClaimsPrincipal user, PlatformRuntimeService s, CancellationToken t)=>s.AddDashboard(r,user,t)).RequireAuthorization().WithTags("Designer");
        e.MapPut("/dashboards/{dashboardId:guid}", (Guid dashboardId, UpdateDashboardRequest r, ClaimsPrincipal user,
            PlatformRuntimeService service, CancellationToken token) => service.UpdateDashboard(dashboardId, r, user, token))
            .RequireAuthorization().WithTags("Designer");
        e.MapPost("/dashboard-widgets", (CreateDashboardWidgetRequest r, ClaimsPrincipal user, PlatformRuntimeService s, CancellationToken t)=>s.AddWidget(r,user,t)).RequireAuthorization().WithTags("Designer");
        e.MapPut("/dashboard-widgets/{widgetId:guid}/order", (Guid widgetId, UpdateDashboardWidgetOrderRequest r, ClaimsPrincipal user,
            PlatformRuntimeService service, CancellationToken token) => service.UpdateDashboardWidgetOrder(widgetId, r, user, token))
            .RequireAuthorization().WithTags("Designer");
        e.MapDelete("/dashboards/{dashboardId:guid}", async (Guid dashboardId, Guid tenantId, ClaimsPrincipal user,
            PlatformRuntimeService service, CancellationToken token) => await service.DeleteDashboard(dashboardId, tenantId, user, token)
                ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization().WithTags("Designer");
        e.MapDelete("/dashboard-widgets/{widgetId:guid}", async (Guid widgetId, Guid tenantId, ClaimsPrincipal user,
            PlatformRuntimeService service, CancellationToken token) => await service.DeleteDashboardWidget(widgetId, tenantId, user, token)
                ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization().WithTags("Designer");
        return e;
    }
}
