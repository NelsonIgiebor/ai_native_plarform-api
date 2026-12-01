
namespace SorteFederation.Portal.EndPoints.Auths;

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/auth/login", async (
            LoginRequest request,
            ANTSoftPortalDbContext db,
            TokenService tokens,
            ISecurityService security,
            HttpContext httpContext,
            IWebHostEnvironment environment,
            CancellationToken cancellationToken) =>
        {
            if (request is null || string.IsNullOrWhiteSpace(request.UserName) || string.IsNullOrWhiteSpace(request.Password))
                return Results.Unauthorized();

            var loginName = request.UserName.Trim();
            var user = await db.Users.Include(x => x.UserRoles)
                                     .ThenInclude(x => x.Role)
                                     .ThenInclude(x => x.RolePermissions)
                                     .ThenInclude(x => x.Permission)
                               .Include(x => x.UserPermissions).ThenInclude(x => x.Permission)
                               .SingleOrDefaultAsync(x => x.Username == loginName || x.Email == loginName, cancellationToken);

            if (user is null || user.IsLockedOut == true || user.RecordState != RecordState.Active ||
                user.Password is null || user.Salt is null ||
                !security.VerifyPasswordHash(request.Password, user.Password, user.Salt))
                return Results.Unauthorized();

            // The legacy OTP implementation was not bound to a password-authenticated
            // challenge. Fail closed for enrolled accounts until secure MFA is available.
            if (user.TwoFactorEnabled)
                return Results.Unauthorized();

            if (!user.UserRoles.Any(x => x.Role is not null)) return Results.Unauthorized();

            if (!IsSystemAdmin(user.UserRoles) && !await HasActiveCompanyAsync(db, user.CompanyId, cancellationToken))
                return Results.Unauthorized();

            if (user.Salt.Length != 16)
            {
                user.Salt = security.GetpasswordSalt();
                user.Password = security.GetpasswordHash(user.Salt, request.Password);
            }
            user.LastLoginDate = DateTime.UtcNow;
            await db.SaveChangesAsync(cancellationToken);

            var auth = tokens.Create(user, user.UserRoles);
            WriteSsoCookie(httpContext, auth.AccessToken, auth.ExpiresAt, environment);
            return Results.Ok(new
            {
                accessToken = auth.AccessToken,
                expiresAt = auth.ExpiresAt,
                user = auth.User,
                mustChangePassword = user.ChangePasswordOnFirstLogin == true
            });
        }).RequireRateLimiting("PortalAuth");

        app.MapGet("/auth/me", (ClaimsPrincipal user) => user.Identity?.IsAuthenticated == true
            ? Results.Ok(new CurrentUserResponse(user.FindFirstValue(ClaimTypes.NameIdentifier)!, null, user.Identity.Name!, user.FindFirstValue(ClaimTypes.Role)!, user.FindAll("permission").Select(x => x.Value).Order().ToArray()))
            : Results.Unauthorized()).RequireAuthorization();

        app.MapPost("/auth/change-password", async (ChangePasswordRequest request, ClaimsPrincipal principal, ANTSoftPortalDbContext db, ISecurityService security, TokenService tokens, HttpContext httpContext, IWebHostEnvironment environment, CancellationToken cancellationToken) =>
        {
            if (request is null || !Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ||
                string.IsNullOrWhiteSpace(request.NewPassword) || request.NewPassword.Length < 12 ||
                request.NewPassword != request.ConfirmPassword)
                return Results.BadRequest("Invalid password change request.");

            var user = await db.Users.Include(x => x.UserRoles).ThenInclude(x => x.Role)
                .ThenInclude(x => x.RolePermissions).ThenInclude(x => x.Permission)
                .Include(x => x.UserPermissions).ThenInclude(x => x.Permission)
                .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

            if (user is null) return Results.Unauthorized();
            if (user.ChangePasswordOnFirstLogin != true && (string.IsNullOrWhiteSpace(request.CurrentPassword)
                || user.Password is null || user.Salt is null
                || !security.VerifyPasswordHash(request.CurrentPassword, user.Password, user.Salt)))
                return Results.BadRequest("The current password is incorrect.");
            if (!IsSystemAdmin(user.UserRoles) && !await HasActiveCompanyAsync(db, user.CompanyId, cancellationToken))
                return Results.Unauthorized();
            user.Salt = security.GetpasswordSalt();
            user.Password = security.GetpasswordHash(user.Salt, request.NewPassword);
            user.ChangePasswordOnFirstLogin = false;
            user.PasswordChangedAt = DateTime.UtcNow;

            await db.SaveChangesAsync(cancellationToken);

            var auth = tokens.Create(user, user.UserRoles);
            WriteSsoCookie(httpContext, auth.AccessToken, auth.ExpiresAt, environment);
            return Results.Ok(new { auth.AccessToken, auth.ExpiresAt, auth.User, mustChangePassword = false });

        }).RequireAuthorization();

        app.MapPost("/auth/verify-otp", () => Results.StatusCode(StatusCodes.Status410Gone))
            .RequireRateLimiting("PortalAuth");

        app.MapPost("/auth/refresh", async (
            ClaimsPrincipal principal,
            ANTSoftPortalDbContext db,
            TokenService tokens,
            HttpContext httpContext,
            IWebHostEnvironment environment,
            CancellationToken cancellationToken) =>
        {
            var userIdValue = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!Guid.TryParse(userIdValue, out var userId))
            {
                return Results.Unauthorized();
            }

            var user = await db.Users
                .Include(x => x.UserRoles).ThenInclude(x => x.Role).ThenInclude(x => x.RolePermissions).ThenInclude(x => x.Permission)
                .Include(x => x.UserPermissions).ThenInclude(x => x.Permission)
                .SingleOrDefaultAsync(x => x.Id == userId, cancellationToken);

            if (user is null || user.IsLockedOut == true || user.RecordState != RecordState.Active || user.UserRoles is null)
            {
                return Results.Unauthorized();
            }

            if (!IsSystemAdmin(user.UserRoles) && !await HasActiveCompanyAsync(db, user.CompanyId, cancellationToken))
                return Results.Unauthorized();

            var auth = tokens.Create(user, user.UserRoles);
            WriteSsoCookie(httpContext, auth.AccessToken, auth.ExpiresAt, environment);
            return Results.Ok(new
            {
                auth.AccessToken,
                auth.ExpiresAt,
                auth.User,
                mustChangePassword = user.ChangePasswordOnFirstLogin == true
            });

        }).RequireAuthorization();

        app.MapPost("/auth/logout", (HttpContext httpContext, IWebHostEnvironment environment) =>
        {
            httpContext.Response.Cookies.Delete(SsoTokenCookie.Name, new CookieOptions
            {
                Path = "/",
                HttpOnly = true,
                Secure = !environment.IsDevelopment() || httpContext.Request.IsHttps,
                SameSite = SameSiteMode.Lax
            });
            httpContext.Response.Cookies.Delete("XSRF-TOKEN", new CookieOptions { Path = "/", SameSite = SameSiteMode.Lax });
            return Results.NoContent();
        }).AllowAnonymous();

        return app;

    }

    private sealed record ChangePasswordRequest(string NewPassword, string ConfirmPassword, string? CurrentPassword = null);

    private static bool IsSystemAdmin(IEnumerable<UserRole> roles) =>
        roles.Any(item => item.Role is not null && RoleNames.IsSuperAdminRole(item.Role.Name));

    private static Task<bool> HasActiveCompanyAsync(ANTSoftPortalDbContext db, Guid? companyId, CancellationToken cancellationToken) =>
        companyId.HasValue && companyId.Value != Guid.Empty
            ? db.Companies.IgnoreQueryFilters().AsNoTracking()
                .AnyAsync(company => company.Id == companyId.Value && company.RecordState == SorteFederation.GlobalEnums.RecordState.Active, cancellationToken)
            : Task.FromResult(false);

    private static void WriteSsoCookie(HttpContext context, string token, DateTimeOffset expiresAt, IWebHostEnvironment environment)
    {
        context.Response.Cookies.Append(SsoTokenCookie.Name, token, new CookieOptions
        {
            HttpOnly = true,
            Secure = !environment.IsDevelopment() || context.Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            Path = "/",
            Expires = expiresAt
        });
        var csrfToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        context.Response.Cookies.Append("XSRF-TOKEN", csrfToken, new CookieOptions
        {
            HttpOnly = false,
            Secure = !environment.IsDevelopment() || context.Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            Path = "/",
            Expires = expiresAt
        });
    }
}
