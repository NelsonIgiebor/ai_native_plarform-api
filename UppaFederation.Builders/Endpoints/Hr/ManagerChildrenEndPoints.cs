
using Microsoft.AspNetCore.Mvc;
using System.Diagnostics;
using UppaFederation.GlobalModels;

namespace UppaFederation.Builders.Endpoints.Hr;

public sealed class ManagerChildrenEndPoints : IAppEndPoints
{
    public void MapEndpoint(IEndpointRouteBuilder group)
    {
        group.MapGet("/manager-children", async ([AsParameters] PersonnelSearchDto model,
            ClaimsPrincipal user, BuilderDbContext db, ILogger<ManagerChildrenEndPoints> logger,
            CancellationToken cancellationToken) =>
        {
            if (!CanReadTenant(user, model.TenantId)) return Results.Forbid();

            var stopwatch = Stopwatch.StartNew();
            var query = db.Personnels.AsNoTracking()
                           .Where(person => person.TenantId == model.TenantId && person.RecordState == RecordState.Active);

            if (model.DepartmentId is Guid departmentId)
                query = query.Where(person => person.DepartmentId == departmentId);

            if (model.JobTitleId is Guid jobTitleId)
                query = query.Where(person => person.JobTitleId == jobTitleId);

            // Keep the database projection flat. Loading manager names through another
            // navigation join is unnecessary; the hierarchy is assembled in memory.
            var rows = await query.Select(person => new
            {
                Id = person.Id,
                ManagerId = person.ManagerId,
                Name = person.Name,
                CompanyName = person.Tenant.Name,
                JobTitleName = person.JobTitle != null ? person.JobTitle.Name : string.Empty,
                DepartmentName = person.Department != null ? person.Department.Name : string.Empty
            }).ToListAsync(cancellationToken);
            var queryElapsedMilliseconds = stopwatch.ElapsedMilliseconds;

            var byId = rows.ToDictionary(person => person.Id);
            var namesById = rows.ToDictionary(person => person.Id, person => person.Name);
            var childrenByManager = rows
                .Where(person => person.ManagerId is Guid managerId && managerId != person.Id && byId.ContainsKey(managerId))
                .GroupBy(person => person.ManagerId!.Value)
                .ToDictionary(group => group.Key, group => group.OrderBy(person => person.Name).ToArray());
            var roots = rows.Where(person => person.ManagerId is null || person.ManagerId == person.Id ||
                                             !byId.ContainsKey(person.ManagerId.Value))
                .OrderBy(person => person.Name)
                .ToList();

            var visited = new HashSet<Guid>();
            PersonnelHierarchyDto BuildNode(Guid id, HashSet<Guid> ancestors)
            {
                var person = byId[id];
                visited.Add(id);
                ancestors.Add(id);
                var node = new PersonnelHierarchyDto
                {
                    Id = person.Id,
                    ManagerId = person.ManagerId,
                    Name = person.Name,
                    CompanyName = person.CompanyName,
                    JobTitleName = person.JobTitleName,
                    DepartmentName = person.DepartmentName,
                    ManagerName = person.ManagerId is Guid managerId && namesById.TryGetValue(managerId, out var managerName)
                        ? managerName : string.Empty,
                    Title = person.JobTitleName
                };

                if (childrenByManager.TryGetValue(id, out var children))
                {
                    foreach (var child in children)
                    {
                        // A malformed manager cycle should not recurse forever.
                        if (!ancestors.Contains(child.Id) && !visited.Contains(child.Id))
                            node.Children.Add(BuildNode(child.Id, ancestors));
                    }
                }
                ancestors.Remove(id);
                return node;
            }

            var tree = roots.Select(person => BuildNode(person.Id, [])).ToList();
            // Promote any remaining records to roots. This makes cyclic or otherwise
            // disconnected reporting chains visible instead of returning an empty chart.
            foreach (var person in rows.OrderBy(person => person.Name))
            {
                if (!visited.Contains(person.Id))
                    tree.Add(BuildNode(person.Id, []));
            }

            stopwatch.Stop();
            logger.LogInformation(
                "Organization chart loaded for tenant {TenantId}: {PersonnelCount} personnel, {RootCount} roots; query {QueryElapsedMilliseconds} ms, tree assembly {AssemblyElapsedMilliseconds} ms.",
                model.TenantId, rows.Count, tree.Count, queryElapsedMilliseconds,
                Math.Max(0, stopwatch.ElapsedMilliseconds - queryElapsedMilliseconds));

            return Results.Ok(tree);
        })
        .WithName("get-manager-children")
        .WithTags("Hr-organization-chart");
    }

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
