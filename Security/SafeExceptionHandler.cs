using LibraryApi.Services;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
namespace LibraryApi.Security;
public sealed class SafeExceptionHandler(ILogger<SafeExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        var status = exception is LibraryException library ? library.Status : 500;
        logger.LogWarning("Request {RequestId} failed with {ErrorType}", context.TraceIdentifier, exception.GetType().Name);
        context.Response.StatusCode = status;
        context.Response.Headers["X-Request-ID"] = context.TraceIdentifier;
        await context.Response.WriteAsJsonAsync(new ProblemDetails
        {
            Status = status, Title = exception is LibraryException ? exception.Message : "The request could not be completed.",
            Extensions = { ["requestId"] = context.TraceIdentifier }
        }, ct);
        return true;
    }
}
