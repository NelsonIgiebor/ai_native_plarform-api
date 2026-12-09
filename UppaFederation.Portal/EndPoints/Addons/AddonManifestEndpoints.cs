
namespace UppaFederation.Portal.EndPoints.Addons;

/// <summary>
/// Provides endpoint mappings for retrieving addon manifests.
/// </summary>
/// <remarks>The addon manifest endpoint requires authorization and reads manifest configuration from the
/// Addons:Manifests section.</remarks>
public static class AddonManifestEndpoints
{
    /// <summary>
    /// Maps the addon manifests endpoint.
    /// </summary>
    /// <remarks>The endpoint requires authorization.</remarks>
    /// <param name="app">The endpoint route builder.</param>
    /// <returns>The endpoint route builder.</returns>
    public static IEndpointRouteBuilder MapAddonManifestEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/addons/manifests", (IConfiguration configuration) =>
        {
            var manifests = configuration.GetSection("Addons:Manifests").Get<List<AddonManifestResponse>>() ?? [];
            return Results.Ok(manifests);
        }).RequireAuthorization();

        return app;
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="Name"></param>
    /// <param name="Tag"></param>
    /// <param name="ScriptUrl"></param>
    /// <param name="ApiVersion"></param>
    /// <param name="Menu"></param>
    /// <param name="Config"></param>
    /// <param name="LoadMode"></param>
    public sealed record AddonManifestResponse(
        string Name,
        string Tag,
        string ScriptUrl,
        string ApiVersion,
        MenuContributionResponse[]? Menu,
        Dictionary<string, object>? Config,
        string? LoadMode);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="Id"></param>
    /// <param name="Label"></param>
    /// <param name="Icon"></param>
    /// <param name="Route"></param>
    /// <param name="ParentMenuId"></param>
    /// <param name="Order"></param>
    /// <param name="RequiredPermission"></param>
    public sealed record MenuContributionResponse(
        string Id,
        string Label,
        string? Icon,
        string Route,
        string? ParentMenuId,
        int? Order,
        string? RequiredPermission);
}
