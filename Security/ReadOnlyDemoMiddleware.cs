using Microsoft.AspNetCore.Mvc.Controllers;
namespace LibraryApi.Security;

/// <summary>Restricts a synthetic-data evaluation site without weakening normal authorisation.</summary>
public sealed class ReadOnlyDemoMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, IConfiguration configuration)
    {
        var endpoint = context.GetEndpoint();
        var controller = endpoint?.Metadata.GetMetadata<ControllerActionDescriptor>() is not null;
        if (configuration.GetValue<bool>("Demo:ReadOnly") && (controller || context.Request.Path.StartsWithSegments("/api")))
        {
            var method = context.Request.Method;
            // Route metadata, not a URL prefix, grants access. New controller aliases default to denied.
            var allowedRead = endpoint?.Metadata.GetMetadata<DemoReadAttribute>() is not null;
            if ((!HttpMethods.IsGet(method) && !HttpMethods.IsHead(method)) || !allowedRead)
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(new { title = "This evaluation demo is read-only. Account access and changes are disabled." });
                return;
            }
        }
        await next(context);
    }
}
