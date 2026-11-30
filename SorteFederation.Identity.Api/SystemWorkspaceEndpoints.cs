namespace SorteFederation.Identity.Api;

public sealed class SystemWorkspaceEndpoints : IEndpointModule
{
    private static readonly Guid PlatformId=Guid.Parse("5e1ee27b-d0b9-44dd-85c2-64fbad98b70b");
    private static readonly Guid WorkspaceId=Guid.Parse("e72acf9e-d028-42a7-b60b-c2c1428bd559");
    public void Map(IEndpointRouteBuilder app)
    {
        var group=app.MapGroup("/api/v1/system/workspaces").WithTags("System workspaces").RequireAuthorization(policy=>policy.RequireAssertion(context=>context.User.IsSystemAdmin())).WithMetadata(new DataScopeMetadata("system"));
        group.MapGet("/",async(Guid? after,IDbContextFactory<IdentityDbContext> contexts,CancellationToken ct)=>
        {
            // A platform-owned workspace lets SystemAdmin build without impersonating a tenant.
            await using(var seed=await contexts.CreateDbContextAsync(ct))
            {
                await using var tx=await seed.BeginTenantAsync(PlatformId,ct);
                await seed.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(91724003)",ct);
                if(!await seed.Tenants.AnyAsync(ct)){seed.Tenants.Add(new(){Id=PlatformId,Name="Sorte platform",AccountKind="Platform",CreatedAt=DateTimeOffset.UtcNow});seed.Workspaces.Add(new(){Id=WorkspaceId,TenantId=PlatformId,Name="Platform apps",CreatedAt=DateTimeOffset.UtcNow});await seed.SaveChangesAsync(ct);}
                await tx.CommitAsync(ct);
            }
            await using var db=await contexts.CreateDbContextAsync(ct);await using var directory=await db.Database.BeginTransactionAsync(ct);
            await db.Database.ExecuteSqlRawAsync("SELECT set_config('app.system_directory','true',true)",ct);
            var result=await (from workspace in db.Workspaces.IgnoreQueryFilters() join owner in db.Tenants.IgnoreQueryFilters() on workspace.TenantId equals owner.Id
                where !after.HasValue || EF.Functions.GreaterThan(ValueTuple.Create(workspace.Id),ValueTuple.Create(after.Value))
                orderby workspace.Id select new{workspace.Id,workspace.Name,workspace.TenantId,workspace.CreatedAt,owner.AccountKind,OwnerName=owner.Name}).Take(100).AsNoTracking().ToArrayAsync(ct);
            await directory.CommitAsync(ct);return Results.Ok(result);
        });
        group.MapPost("/",async(SystemWorkspaceRequest request,HttpContext http,IdentityDbContext db,CancellationToken ct)=>
        {
            if(!IdentityInput.NameValid(request.Name))return Results.BadRequest();
            var owner=request.OwnerId??PlatformId;await using var tx=await db.BeginTenantAsync(owner,ct);
            if(!await db.Tenants.AnyAsync(ct))return Results.NotFound();
            var workspace=new Workspace{Id=Guid.NewGuid(),TenantId=owner,Name=request.Name.Trim(),CreatedAt=DateTimeOffset.UtcNow};db.Workspaces.Add(workspace);db.Audit(owner,http.User.UserId(),"system.workspace.created",DateTimeOffset.UtcNow);await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
            return Results.Ok(new{workspace.Id,workspace.Name,workspace.TenantId});
        });
    }
    public sealed record SystemWorkspaceRequest(string Name,Guid? OwnerId=null);
}
