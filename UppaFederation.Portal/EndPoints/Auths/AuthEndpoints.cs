
namespace UppaFederation.Portal.EndPoints.Auths;

/// <summary>
/// Provides authentication endpoints for user login, profile retrieval, password changes, token refresh, logout, and
/// OTP verification.
/// </summary>
public static class AuthEndpoints
{
    /// <summary>
    /// Maps authentication-related endpoints onto the specified endpoint route builder.
    /// </summary>
    /// <remarks>Maps login, current-user, password-change, OTP verification, token refresh, and logout
    /// operations.</remarks>
    /// <param name="app">The endpoint route builder where authentication endpoints are mapped.</param>
    /// <returns>The endpoint route builder with authentication endpoints mapped.</returns>
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/auth/login", async (
            LoginRequest request,
            UppaPortalDbContext db,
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

        app.MapPost("/auth/change-password", async (ChangePasswordRequest request, ClaimsPrincipal principal, UppaPortalDbContext db, ISecurityService security, TokenService tokens, HttpContext httpContext, IWebHostEnvironment environment, CancellationToken cancellationToken) =>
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
            UppaPortalDbContext db,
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

    /// <summary>
    /// Represents the credentials and confirmation required to change a password.
    /// </summary>
    /// <param name="NewPassword">The new password.</param>
    /// <param name="ConfirmPassword">The confirmation of the new password.</param>
    /// <param name="CurrentPassword">The user's current password.</param>
    private sealed record ChangePasswordRequest(string NewPassword, string ConfirmPassword, string? CurrentPassword = null);

    /// <summary>
    /// Determines whether the specified roles include a system administrator role.
    /// </summary>
    /// <param name="roles">The roles to evaluate.</param>
    /// <returns><see langword="true"/> if a role is a system administrator role; otherwise, <see langword="false"/>.</returns>
    private static bool IsSystemAdmin(IEnumerable<UserRole> roles) =>
        roles.Any(item => item.Role is not null && RoleNames.IsSuperAdminRole(item.Role.Name));

    /// <summary>
    /// Determines whether a company is active.
    /// </summary>
    /// <remarks>Query filters are ignored, and query tracking is disabled.</remarks>
    /// <param name="db">The portal database context used to query companies.</param>
    /// <param name="companyId">The identifier of the company to check.</param>
    /// <param name="cancellationToken">The token that cancels the operation.</param>
    /// <returns>A task that represents the asynchronous operation. The task result is <see langword="true"/> when the company
    /// exists and is active; otherwise, <see langword="false"/>.</returns>
    private static Task<bool> HasActiveCompanyAsync(UppaPortalDbContext db, Guid? companyId, CancellationToken cancellationToken) =>
        companyId.HasValue && companyId.Value != Guid.Empty
            ? db.Companies.IgnoreQueryFilters().AsNoTracking()
                .AnyAsync(company => company.Id == companyId.Value && company.RecordState == UppaFederation.GlobalEnums.RecordState.Active, cancellationToken)
            : Task.FromResult(false);

    /// <summary>
    /// Writes the SSO authentication token and CSRF token cookies for the current HTTP response.
    /// </summary>
    /// <remarks>The XSRF cookie is readable by client-side scripts; the SSO cookie is HTTP-only.</remarks>
    /// <param name="context">The HTTP context containing the response and request.</param>
    /// <param name="token">The SSO authentication token.</param>
    /// <param name="expiresAt">The expiration time for both cookies.</param>
    /// <param name="environment">The web hosting environment used to determine cookie security settings.</param>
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
