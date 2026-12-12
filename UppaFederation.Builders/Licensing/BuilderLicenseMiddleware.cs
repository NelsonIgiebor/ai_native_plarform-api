namespace UppaFederation.Builders.Licensing;

public sealed class BuilderLicenseMiddleware(RequestDelegate next)
{
    /// <summary>
    /// Validates the builder license before invoking the next middleware.
    /// </summary>
    /// <remarks>Health and license-status requests bypass license validation. Requests rejected for an
    /// invalid license receive HTTP 503 with problem-details content.</remarks>
    /// <param name="context">The HTTP context for the current request.</param>
    /// <param name="licenses">The builder license service used to determine license status.</param>
    /// <returns>A task that represents the asynchronous middleware operation.</returns>
    public async Task InvokeAsync(HttpContext context, BuilderLicenseService licenses)
    {
        if (context.Request.Path.StartsWithSegments("/health") ||
            context.Request.Path.StartsWithSegments("/alive") ||
            context.Request.Path.StartsWithSegments("/ready") ||
            context.Request.Path.StartsWithSegments("/api/v1/license/status"))
        {
            await next(context);
            return;
        }

        var status = licenses.GetStatus();
        if (!status.Allowed)
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            context.Response.ContentType = "application/problem+json";
            await context.Response.WriteAsJsonAsync(new Microsoft.AspNetCore.Mvc.ProblemDetails
            {
                Status = StatusCodes.Status503ServiceUnavailable,
                Title = "Builder license is not valid.",
                Detail = status.Message,
                Type = $"https://invalidlicensing.uppaplatform.com/{status.State}",
                Extensions = { ["licenseState"] = status.State }
            }, context.RequestAborted);
            return;
        }

        context.Response.Headers["X-Uppa-License-State"] = status.State;
        await next(context);
    }
}
