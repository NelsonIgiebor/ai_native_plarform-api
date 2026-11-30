using Microsoft.AspNetCore.Diagnostics;
using Npgsql;
using Microsoft.EntityFrameworkCore; 

namespace SorteFederation.Identity.Api;

public sealed class IdentityExceptionHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        var (status, title) = exception switch
        {
            IdentityFailure failure => (failure.Status, failure.Message),
            BadHttpRequestException bad => (bad.StatusCode, "Invalid request."),
            DbUpdateException { InnerException: PostgresException { SqlState: "23505" } } => (409, "The account or name already exists."),
            _ => (500, "An unexpected identity error occurred.")
        };
        await Results.Problem(statusCode: status, title: title,
            extensions: new Dictionary<string, object?> { ["traceId"] = context.TraceIdentifier }).ExecuteAsync(context);
        return true;
    }
}
