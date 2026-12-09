 
using System.Linq.Expressions;
namespace UppaFederation.Portal.EndPoints;

/// <summary>
/// Provides tenant-aware CRUD endpoint mapping for entity types.
/// </summary>
/// <remarks>Maps GET, POST, PUT, and DELETE routes while enforcing tenant isolation and system administrator
/// authorization for privileged resources.</remarks>
internal static class EntityEndpointBuilder
{
    public static void MapCrud(IEndpointRouteBuilder group, Type type, string route, string tag)
    {
        var tenantProperty = type.GetProperty("CompanyId");
        var privilegedResource = IsPrivilegedResource(type);
        var systemAdminRequiredForWrites = tenantProperty is null || privilegedResource;

        group.MapGet(route, (UppaPortalDbContext db, ClaimsPrincipal user) =>
        {
            if (privilegedResource && !IsSystemAdmin(user)) return Results.Forbid();
            if (tenantProperty is not null && !IsSystemAdmin(user) && !TryGetTenantId(user, out _)) return Results.Forbid();
            var tenantId = tenantProperty is null || IsSystemAdmin(user) ? (Guid?)null : GetTenantId(user);
            return Results.Ok(Query(db, type, tenantId));
        }).WithTags(tag);

        group.MapGet(route + "/{id:guid}", async (Guid id, UppaPortalDbContext db, ClaimsPrincipal user, CancellationToken token) =>
        {
            if (privilegedResource && !IsSystemAdmin(user)) return Results.Forbid();
            var tenantId = tenantProperty is null || IsSystemAdmin(user) ? (Guid?)null : GetTenantIdOrNull(user);
            if (tenantProperty is not null && !IsSystemAdmin(user) && tenantId is null) return Results.Forbid();
            var value = await db.FindAsync(type, new object?[] { id }, token);
            if (value is not null && tenantId.HasValue && !BelongsToTenant(value, tenantProperty!, tenantId.Value)) value = null;
            return value is null ? Results.NotFound() : Results.Ok(value);
        }).WithTags(tag);

        if (type == typeof(User))
        {
            group.MapPost(route, () => Results.StatusCode(StatusCodes.Status405MethodNotAllowed))
                .RequireAuthorization("SystemAdmin").WithTags(tag);
            group.MapPut(route + "/{id:guid}", () => Results.StatusCode(StatusCodes.Status405MethodNotAllowed))
                .RequireAuthorization("SystemAdmin").WithTags(tag);
            group.MapDelete(route + "/{id:guid}", () => Results.StatusCode(StatusCodes.Status405MethodNotAllowed))
                .RequireAuthorization("SystemAdmin").WithTags(tag);
            return;
        }

        group.MapPost(route, async (JsonElement body, UppaPortalDbContext db, ClaimsPrincipal user, CancellationToken token) =>
        {
            if (systemAdminRequiredForWrites && !IsSystemAdmin(user)) return Results.Forbid();
            var tenantId = tenantProperty is null || IsSystemAdmin(user) ? (Guid?)null : GetTenantIdOrNull(user);
            if (tenantProperty is not null && !IsSystemAdmin(user) && tenantId is null) return Results.Forbid();
            var value = body.Deserialize(type, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            if (value is null) return Results.BadRequest();
            if (tenantId.HasValue) tenantProperty!.SetValue(value, tenantId.Value);
            db.Add(value);
            await db.SaveChangesAsync(token);
            return Results.Created($"{route}/{type.GetProperty(nameof(BaseEntity.Id)).GetValue(value)}", value);
        }).WithTags(tag);

        group.MapPut(route + "/{id:guid}", async (Guid id, JsonElement body, UppaPortalDbContext db, ClaimsPrincipal user, CancellationToken token) =>
        {
            if (systemAdminRequiredForWrites && !IsSystemAdmin(user)) return Results.Forbid();
            var tenantId = tenantProperty is null || IsSystemAdmin(user) ? (Guid?)null : GetTenantIdOrNull(user);
            if (tenantProperty is not null && !IsSystemAdmin(user) && tenantId is null) return Results.Forbid();
            var current = await db.FindAsync(type, new object?[] { id }, token);
            if (current is not null && tenantId.HasValue && !BelongsToTenant(current, tenantProperty!, tenantId.Value)) current = null;
            var replacement = body.Deserialize(type, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            if (current is null || replacement is null) return Results.NotFound();
            if (tenantId.HasValue) tenantProperty!.SetValue(replacement, tenantId.Value);
            db.Entry(current).CurrentValues.SetValues(replacement);
            await db.SaveChangesAsync(token);
            return Results.Ok(current);
        }).WithTags(tag);

        group.MapDelete(route + "/{id:guid}", async (Guid id, UppaPortalDbContext db, ClaimsPrincipal user, CancellationToken token) =>
        {
            if (systemAdminRequiredForWrites && !IsSystemAdmin(user)) return Results.Forbid();
            var tenantId = tenantProperty is null || IsSystemAdmin(user) ? (Guid?)null : GetTenantIdOrNull(user);
            if (tenantProperty is not null && !IsSystemAdmin(user) && tenantId is null) return Results.Forbid();
            var value = await db.FindAsync(type, new object?[] { id }, token);
            if (value is not null && tenantId.HasValue && !BelongsToTenant(value, tenantProperty!, tenantId.Value)) value = null;
            if (value is null) return Results.NotFound();
            db.Remove(value);
            await db.SaveChangesAsync(token);
            return Results.NoContent();
        }).WithTags(tag);

    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="db"></param>
    /// <param name="type"></param>
    /// <param name="tenantId"></param>
    /// <returns></returns>
    private static List<object> Query(UppaPortalDbContext db, Type type, Guid? tenantId)
    {
        var set = (IQueryable)typeof(DbContext).GetMethod(nameof(DbContext.Set), Type.EmptyTypes)!.MakeGenericMethod(type).Invoke(db, null)!;
        if (tenantId.HasValue)
        {
            var property = type.GetProperty("CompanyId")!;
            var parameter = Expression.Parameter(type, "entity");
            var member = Expression.Property(parameter, property);
            var target = Expression.Constant(tenantId.Value, typeof(Guid));
            Expression comparison = property.PropertyType == typeof(Guid?)
                ? Expression.Equal(member, Expression.Convert(target, typeof(Guid?)))
                : Expression.Equal(member, target);
            var predicate = Expression.Lambda(comparison, parameter);
            var where = typeof(Queryable).GetMethods().Single(method => method.Name == nameof(Queryable.Where)
                && method.GetParameters().Length == 2
                && method.GetParameters()[1].ParameterType.IsGenericType
                && method.GetParameters()[1].ParameterType.GetGenericTypeDefinition() == typeof(Expression<>))
                .MakeGenericMethod(type);
            set = (IQueryable)where.Invoke(null, [set, predicate])!;
        }
        return set.Cast<object>().ToList();
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="user"></param>
    /// <returns></returns>
    private static bool IsSystemAdmin(ClaimsPrincipal user) =>
        user.FindAll(ClaimTypes.Role).Any(role => UppaFederation.ANTApplications.Services.RoleNames.IsSuperAdminRole(role.Value));

    /// <summary>
    /// 
    /// </summary>
    /// <param name="type"></param>
    /// <returns></returns>
    private static bool IsPrivilegedResource(Type type) =>
        type == typeof(User) || type == typeof(Role) || type == typeof(Permission)
        || type == typeof(UserRole) || type == typeof(UserPermission) || type == typeof(UserGroup)
        || type == typeof(Group) || type == typeof(GroupRole) || type == typeof(GroupPermission)
        || type == typeof(RolePermission) || type == typeof(UserSession) || type == typeof(UserDataGridProperty);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="user"></param>
    /// <param name="tenantId"></param>
    /// <returns></returns>
    private static bool TryGetTenantId(ClaimsPrincipal user, out Guid tenantId) =>
        Guid.TryParse(user.FindFirstValue("company_id") ?? user.FindFirstValue("companyId") ?? user.FindFirstValue("tenant_id") ?? user.FindFirstValue("tenantId"), out tenantId)
        && tenantId != Guid.Empty;

    /// <summary>
    /// 
    /// </summary>
    /// <param name="user"></param>
    /// <returns></returns>
    private static Guid? GetTenantIdOrNull(ClaimsPrincipal user) => TryGetTenantId(user, out var id) ? id : null;

    /// <summary>
    /// 
    /// </summary>
    /// <param name="user"></param>
    /// <returns></returns>
    private static Guid GetTenantId(ClaimsPrincipal user) => GetTenantIdOrNull(user)!.Value;

    /// <summary>
    /// 
    /// </summary>
    /// <param name="entity"></param>
    /// <param name="property"></param>
    /// <param name="tenantId"></param>
    /// <returns></returns>
    private static bool BelongsToTenant(object entity, System.Reflection.PropertyInfo property, Guid tenantId)
    {
        var value = property.GetValue(entity);
        return value is Guid id && id == tenantId;
    }
}
