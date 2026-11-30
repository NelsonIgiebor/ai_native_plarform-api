
using Microsoft.AspNetCore.Mvc;
using SorteFederation.GlobalModels;

namespace SorteFederation.Builders.Endpoints.Hr;

public sealed class ManagerChildrenEndPoints : IAppEndPoints
{
    public void MapEndpoint(IEndpointRouteBuilder group)
    {
        group.MapGet("/manager-children", async ([AsParameters] PersonnelSearchDto model,
            ClaimsPrincipal user, BuilderDbContext db, CancellationToken cancellationToken) =>
        {
            if (!CanReadTenant(user, model.TenantId)) return Results.Forbid();

            var query = db.Personnels.AsNoTracking()
                           .Where(person => person.TenantId == model.TenantId );

            if (model.DepartmentId is Guid departmentId)
                query = query.Where(person => person.DepartmentId == departmentId);

            if (model.JobTitleId is Guid jobTitleId)
                query = query.Where(person => person.JobTitleId == jobTitleId);

            var personnel = await query.Select(person => new PersonnelHierarchyDto
            {
                Id = person.Id,
                ManagerId = person.ManagerId,
                Name = person.Name,
                CompanyName = person.Tenant.Name,
                JobTitleName = person.JobTitle != null ? person.JobTitle.Name : string.Empty,
                DepartmentName = person.Department != null ? person.Department.Name : string.Empty,
                ManagerName = person.PersonnelManager != null ? person.PersonnelManager.Name : string.Empty,
                Title = person.JobTitle != null ? person.JobTitle.Name : string.Empty
            }).ToListAsync(cancellationToken);

            var tree = personnel.Where(person => person.ManagerId is null)
                .Select(person => new PersonnelHierarchyDto
                {
                    Id = person.Id,
                    ManagerId = person.ManagerId,
                    Name = person.Name,
                    CompanyName = person.CompanyName,
                    JobTitleName = person.JobTitleName,
                    DepartmentName = person.DepartmentName,
                    ManagerName = person.ManagerName,
                    Title = person.Title,
                    Children = LoadManagerAndChildren(personnel, person.Id)
                })
                .OrderBy(person => person.Name)
                .ToList();

            return Results.Ok(tree);
        })
        .WithName("get-manager-children")
        .WithTags("Hr-organization-chart");
    }

    private static List<PersonnelHierarchyDto> LoadManagerAndChildren(
        IReadOnlyCollection<PersonnelHierarchyDto> personnel, Guid parentId) =>
        personnel.Where(person => person.ManagerId == parentId)
            .Select(person => new PersonnelHierarchyDto
            {
                Id = person.Id,
                ManagerId = person.ManagerId,
                Name = person.Name,
                CompanyName = person.CompanyName,
                JobTitleName = person.JobTitleName,
                Title = person.Title,
                DepartmentName = person.DepartmentName,
                ManagerName = person.ManagerName,
                Children = LoadManagerAndChildren(personnel, person.Id)
            })
            .ToList();

    private static bool CanReadTenant(ClaimsPrincipal user, Guid tenantId)
    {
        if (tenantId == Guid.Empty || user.Identity?.IsAuthenticated != true) return false;
        if (BuilderRoleNames.IsSystemAdmin(user)) return true;
        return user.IsInRole(BuilderRoleNames.TenantAdmin) &&
            Guid.TryParse(user.FindFirstValue("tenant_id") ?? user.FindFirstValue("company_id") ??
                user.FindFirstValue("companyId"), out var claim) && claim == tenantId;
    }
}

public sealed class PersonnelSearchDto : SearchBaseDto
{
    [FromQuery]
    public Guid TenantId { get; set; }

    [FromQuery]
    public Guid? JobTitleId { get; set; }

    [FromQuery]
    public Guid? DepartmentId { get; set; }
}

public sealed class PersonnelHierarchyDto
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid? ManagerId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string CompanyName { get; set; } = string.Empty;
    public string ManagerName { get; set; } = string.Empty;
    public string JobTitleName { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string DepartmentName { get; set; } = string.Empty;
    public List<PersonnelHierarchyDto> Children { get; set; } = [];
}
