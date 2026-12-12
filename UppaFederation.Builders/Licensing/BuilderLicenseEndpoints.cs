namespace UppaFederation.Builders.Licensing;

public static class BuilderLicenseEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/v1/license/status", (HttpContext context, BuilderLicenseService service) =>
        {
            if (!BuilderRoleNames.IsSystemAdmin(context.User)) return Results.Forbid();
            return Results.Ok(service.GetStatus());
        }).RequireAuthorization().WithTags("Licensing").WithName("GetBuilderLicenseStatus");
    }
}
