using System.Security.Cryptography;
using System.Text;
using UppaFederation.Integrations.Logo.Responses.Base;

namespace UppaFederation.Integrations.Logo.Endpoints;

public static class EndpointHelpers
{
    /// <summary>200 with the body when IsSuccessful, otherwise 400 with the same body (Message explains why).</summary>
    public static IResult ToResult<T>(BaseLogoResponse<T> response) where T : class, new() =>
        response.IsSuccessful ? Results.Ok(response) : Results.BadRequest(response);
}

/// <summary>Requires a valid X-Api-Key header (value from configuration "Security:ApiKey").</summary>
public class ApiKeyFilter : IEndpointFilter
{
    private readonly byte[] expected;

    public ApiKeyFilter(IConfiguration configuration)
    {
        var key = configuration["Security:ApiKey"];
        if (string.IsNullOrWhiteSpace(key))
            throw new InvalidOperationException("Security:ApiKey is not configured.");
        expected = Encoding.UTF8.GetBytes(key);
    }

    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var provided = context.HttpContext.Request.Headers["X-Api-Key"].ToString();
        var ok = CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(provided), expected);
        return ok ? next(context) : ValueTask.FromResult<object?>(Results.Unauthorized());
    }
}

/// <summary>Keeps client errors (bad query value, malformed JSON) as 400 instead of letting the global handler turn them into 500.</summary>
public class BadRequestExceptionHandler : Microsoft.AspNetCore.Diagnostics.IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not BadHttpRequestException bad) return false;

        context.Response.StatusCode = bad.StatusCode;
        await context.Response.WriteAsJsonAsync(new Microsoft.AspNetCore.Mvc.ProblemDetails
        {
            Status = bad.StatusCode,
            Title = "Bad request",
            Detail = bad.Message
        }, cancellationToken);
        return true;
    }
}
