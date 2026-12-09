namespace LibraryApi.Security;

/// <summary>Keep secure-cookie/CSRF guarantees when no HTTPS redirect target is configured.</summary>
public sealed class AccountTransportMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, IConfiguration configuration)
    {
        var accountRequest = context.Request.Path.StartsWithSegments("/api/auth")
            || context.Request.Path.StartsWithSegments("/api/session");
        if (!context.Request.IsHttps && accountRequest && !configuration.GetValue<bool>("Demo:ReadOnly"))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new { title = "Use HTTPS for account and session requests." });
            return;
        }
        await next(context);
    }
}
