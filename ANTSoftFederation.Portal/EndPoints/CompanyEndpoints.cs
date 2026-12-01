namespace SorteFederation.Portal.EndPoints;

public class CompaniesEndPoints : IAppEndPoints
{
    public void MapEndpoint(IEndpointRouteBuilder group)
    { 
        group.MapGet("/companies", async (
            ICompanyService companyService,
            ClaimsPrincipal user,
            int page = 1,
            int pageSize = 20,
            string search = null
            ) =>
        {
            var isSystemAdmin = RoleNames.IsSuperAdmin(user);
            var tenantId = GetTenantId(user);
            if (!isSystemAdmin && tenantId is null) return Results.Forbid();
            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 1, 100);
            try
            {
                var (companies, totalCount) = await companyService.GetCompaniesAsync(page, pageSize, search, isSystemAdmin ? null : tenantId);

                return Results.Ok(new { companies, totalCount, page, pageSize });
            }
            catch (Exception ex)
            {
                return Results.Problem("The company list could not be loaded.");
            }
        })
        .WithTags("Companies")
        .WithName("GetCompanies")
        .RequireAuthorization();

        group.MapGet("/companies/{id:guid}", async (Guid id, ClaimsPrincipal user, ICompanyService companyService) =>
        {
            if (!CanAccessCompany(user, id)) return Results.NotFound();
            try
            {
                var company = await companyService.GetCompanyByIdAsync(id);

                if (company == null)
                    return Results.NotFound($"Company with ID {id} not found.");

                return Results.Ok(company);
            }
            catch (Exception ex)
            {
                return Results.Problem("The company record could not be loaded.");
            }
        })
        .WithTags("Companies")
        .WithName("GetCompanyById")
        .RequireAuthorization()
        ;
         
        group.MapPost("/companies", async (CreateCompanyDto createDto, ClaimsPrincipal user, ICompanyService companyService) =>
        {
            if (!user.FindAll(ClaimTypes.Role).Any(claim => RoleNames.IsSuperAdminRole(claim.Value)))
                return Results.Forbid();

            try
            {  
                var companyId = await companyService.CreateCompanyAsync(createDto);

                return Results.Created($"/companies/{companyId}", companyId);
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(ex.Message);
            }
            catch (Exception ex)
            {
            return Results.Problem("The company could not be created.");
            }
        })
        .WithTags("Companies")
        .WithName("CreateCompany")
        .RequireAuthorization();

        group.MapPost("/companies/{id:guid}/logo", async (
            Guid id,
            IFormFile file,
            ClaimsPrincipal user,
            ICompanyService companyService,
            CancellationToken cancellationToken) =>
        {
            if (!user.FindAll(ClaimTypes.Role).Any(claim => RoleNames.IsSuperAdminRole(claim.Value)))
                return Results.Forbid();

            try
            {
                var logoUrl = await companyService.UploadCompanyLogoAsync(id, file, cancellationToken);
                return Results.Ok(new { logoUrl });
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(ex.Message);
            }
        })
        .WithTags("Companies")
        .WithName("UploadCompanyLogo")
        .DisableAntiforgery()
        .RequireAuthorization();

        group.MapGet("/companies/{id:guid}/logo", async (Guid id, ClaimsPrincipal user, ICompanyService companyService, CancellationToken cancellationToken) =>
        {
            if (!CanAccessCompany(user, id)) return Results.NotFound();
            var logo = await companyService.GetCompanyLogoAsync(id, cancellationToken);
            return logo is null
                ? Results.NotFound()
                : Results.File(logo.FilePath, logo.ContentType);
        })
        .WithTags("Companies")
        .WithName("GetCompanyLogo")
        .RequireAuthorization();
         
        group.MapPut("/companies/{id:guid}", async (Guid id, UpdateCompanyDto updateDto, ClaimsPrincipal user, ICompanyService companyService) =>
        {
            if (!user.FindAll(ClaimTypes.Role).Any(claim => RoleNames.IsSuperAdminRole(claim.Value)))
                return Results.Forbid();

            try
            {
                var success = await companyService.UpdateCompanyAsync(id, updateDto);

                if (!success)
                    return Results.NotFound($"Company with ID {id} not found.");

                return Results.Ok($"Company {id} updated successfully.");
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(ex.Message);
            }
            catch (Exception ex)
            {
                return Results.Problem("The company could not be updated.");
            }
        })
        .WithTags("Companies")
        .WithName("UpdateCompany")
        .RequireAuthorization();
         
        group.MapDelete("/companies/{id:guid}", async (Guid id, ClaimsPrincipal user, ICompanyService companyService) =>
        {
            if (!user.FindAll(ClaimTypes.Role).Any(claim => RoleNames.IsSuperAdminRole(claim.Value)))
                return Results.Forbid();

            try
            {
                var success = await companyService.DeleteCompanyAsync(id);

                if (!success)
                    return Results.NotFound($"Company with ID {id} not found.");

                return Results.Ok($"Company {id} deleted successfully.");
            }
            catch (Exception ex)
            {
                return Results.Problem("The company could not be deleted.");
            }
        })
        .WithTags("Companies")
        .WithName("DeleteCompany")
        .RequireAuthorization();
    }

    private static Guid? GetTenantId(ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue("company_id") ?? user.FindFirstValue("companyId") ?? user.FindFirstValue("tenant_id") ?? user.FindFirstValue("tenantId"), out var id)
            && id != Guid.Empty ? id : null;

    private static bool CanAccessCompany(ClaimsPrincipal user, Guid companyId) =>
        RoleNames.IsSuperAdmin(user) || GetTenantId(user) == companyId;
}


/*public sealed class CompanyEndpoints : IAppEndPoints
{
    public void MapEndpoint(IEndpointRouteBuilder group) => EntityEndpointBuilder.MapCrud(group, typeof(Company), "/companies", "Company");
}*/
 
