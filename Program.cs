using System.Diagnostics;
using System.Security.Claims;
using System.Threading.RateLimiting;
using LibraryApi.Configuration;
using LibraryApi.Data;
using LibraryApi.Security;
using LibraryApi.Services;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole();
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 65536);
builder.Services.AddOptions<RuntimeModeSettings>().Configure(settings =>
    {
        settings.ReadOnly = builder.Configuration["Demo:ReadOnly"];
        settings.DisableRegistration = builder.Configuration["Demo:DisableRegistration"];
        settings.AllowedHosts = builder.Configuration["AllowedHosts"];
    })
    .Validate(settings => settings.ReadOnly is null || bool.TryParse(settings.ReadOnly, out _),
        "Demo:ReadOnly must be true or false.")
    .Validate(settings => settings.DisableRegistration is null || bool.TryParse(settings.DisableRegistration, out _),
        "Demo:DisableRegistration must be true or false.")
    .Validate(settings => !builder.Environment.IsProduction() || bool.TryParse(settings.ReadOnly, out _),
        "Production requires an explicit Demo:ReadOnly setting.")
    .Validate(settings => !builder.Environment.IsProduction() || RuntimeModeSettings.HasExactHosts(settings.AllowedHosts),
        "Production requires explicit AllowedHosts names without wildcards, schemes or ports.").ValidateOnStart();
builder.Services.AddOptions<JwtSettings>().BindConfiguration("Jwt")
    .Validate(settings => JwtSigningKeyPolicy.IsAcceptable(settings.Key),
        "Jwt:Key must be a new independently generated signing key of at least 32 UTF-8 bytes; "
        + "blank, malformed, placeholder and previously exposed values are not allowed. Configure it outside source control.")
    .Validate(settings => !string.IsNullOrWhiteSpace(settings.Issuer), "Jwt:Issuer is required.")
    .Validate(settings => !string.IsNullOrWhiteSpace(settings.Audience), "Jwt:Audience is required.").ValidateOnStart();
builder.Services.AddOptions<DatabaseSettings>().BindConfiguration("ConnectionStrings")
    .Validate(settings => !string.IsNullOrWhiteSpace(settings.Default),
        "ConnectionStrings:Default is required. Configure it outside source control.").ValidateOnStart();
builder.Services.AddAuthentication("Request")
    .AddPolicyScheme("Request", "Browser or Bearer", options => options.ForwardDefaultSelector = context =>
        context.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? "Bearer" : "Browser")
    .AddJwtBearer()
    .AddCookie("Browser", options =>
    {
        options.Cookie.Name = "__Host-LibrarySession";
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.ExpireTimeSpan = TimeSpan.FromHours(2);
        options.SlidingExpiration = false;
        options.Events.OnRedirectToLogin = context => { context.Response.StatusCode = 401; context.Response.Headers.WWWAuthenticate = "Bearer"; return Task.CompletedTask; };
        options.Events.OnRedirectToAccessDenied = context => { context.Response.StatusCode = 403; return Task.CompletedTask; };
        options.Events.OnValidatePrincipal = async context =>
        {
            if (!int.TryParse(context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
            { context.RejectPrincipal(); return; }
            var db = context.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
            var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == id, context.HttpContext.RequestAborted);
            if (user is null || user.Role != context.Principal?.FindFirstValue(ClaimTypes.Role)) context.RejectPrincipal();
        };
    });
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<JwtSettings>>((options, settings) => options.TokenValidationParameters = settings.Value.CreateValidationParameters());
builder.Services.AddAuthorization(options => options.AddPolicy("Admin",
    policy => policy.RequireAuthenticatedUser().AddRequirements(new CurrentAdminRequirement())));
builder.Services.AddScoped<IAuthorizationHandler, CurrentAdminHandler>();
var protection = builder.Services
    .AddDataProtection()
    .SetApplicationName("LibraryApi");

if (builder.Configuration["DataProtection:KeyPath"] is { Length: > 0 } keyPath)
{
    var resolvedPath = Path.GetFullPath(
        keyPath,
        builder.Environment.ContentRootPath);

    protection.PersistKeysToFileSystem(
        new DirectoryInfo(resolvedPath));
}
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-CSRF-TOKEN";
    options.Cookie.Name = "__Host-LibraryCsrf";
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Strict;
});
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = 429;
    options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<SafeExceptionHandler>();
builder.Services.AddControllers();
builder.Services.AddRazorPages(options =>
{
    foreach (var route in new[] { "/catalogue", "/book/{id:int}", "/loans", "/history", "/dashboard", "/profile",
        "/admin", "/admin/loans", "/admin/users", "/admin/inventory", "/login", "/register", "/help" })
        options.Conventions.AddPageRoute("/Index", route);
});
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<LibraryService>();
builder.Services.AddScoped<UserAdministrationService>();
builder.Services.AddScoped<TokenService>();
builder.Services.AddDbContext<AppDbContext>((services, options) =>
    options.UseSqlServer(services.GetRequiredService<IOptions<DatabaseSettings>>().Value.Default));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization", Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT",
        In = ParameterLocation.Header, Description = "Paste the token only; Swagger adds the Bearer prefix."
    });
    options.OperationFilter<SwaggerAuthorizationOperationFilter>();
});

var app = builder.Build();
if (builder.Configuration["maintenance"] is { Length: > 0 } maintenance)
{
    await MaintenanceCommands.Run(app.Services, builder.Configuration, maintenance);
    return;
}
// Validate required settings before the host starts. ValidateOnStart still applies, but a failure inside
// host start can be reported as a disposed-provider error by hosts that wrap startup (WebApplicationFactory).
_ = app.Services.GetRequiredService<IOptions<RuntimeModeSettings>>().Value;
_ = app.Services.GetRequiredService<IOptions<JwtSettings>>().Value;
_ = app.Services.GetRequiredService<IOptions<DatabaseSettings>>().Value;
if (!app.Environment.IsDevelopment()) app.UseHsts();
app.UseHttpsRedirection();
app.Use(async (context, next) =>
{
    var timer = Stopwatch.StartNew();
    context.Response.OnStarting(() =>
    {
        context.Response.Headers["X-Request-ID"] = context.TraceIdentifier;
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
        if (!(app.Environment.IsDevelopment() && context.Request.Path.StartsWithSegments("/swagger")))
            context.Response.Headers["Content-Security-Policy"] = "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; frame-ancestors 'none'; form-action 'self'; base-uri 'self'";
        if (context.Request.Path.StartsWithSegments("/api")) context.Response.Headers.CacheControl = "no-store";
        return Task.CompletedTask;
    });
    try { await next(); }
    finally
    {
        app.Logger.LogInformation("Request {RequestId} {Method} {Endpoint} completed {StatusCode} in {ElapsedMs}ms",
            context.TraceIdentifier, context.Request.Method,
            (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? "unmatched",
            context.Response.StatusCode, timer.ElapsedMilliseconds);
    }
});
app.UseExceptionHandler(new ExceptionHandlerOptions { SuppressDiagnosticsCallback = _ => true });
app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
app.UseMiddleware<ReadOnlyDemoMiddleware>();
app.UseMiddleware<AccountTransportMiddleware>();
app.UseAuthentication();
app.Use(async (context, next) =>
{
    var unsafeMethod = !HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method) && !HttpMethods.IsOptions(context.Request.Method);
    var bearer = context.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase);
    if (unsafeMethod && !bearer && (context.Request.Cookies.ContainsKey("__Host-LibrarySession")
        || context.Request.Path.StartsWithSegments("/api/session")))
    {
        try { await context.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(context); }
        catch (AntiforgeryValidationException) { context.Response.StatusCode = 400; await context.Response.WriteAsJsonAsync(new { title = "Refresh the page and retry the request." }); return; }
    }
    await next();
});
app.UseAuthorization();
if (app.Environment.IsDevelopment()) { app.UseSwagger(); app.UseSwaggerUI(); }
app.MapControllers();
app.MapRazorPages();
app.MapGet("/health", () => Results.Ok(new { status = "healthy" }));
app.MapGet("/ready", async (AppDbContext db, CancellationToken ct) =>
{
    try
    {
        if (!await db.Database.CanConnectAsync(ct)) return Results.StatusCode(503);
        // An open connection alone does not prove the application schema is usable.
        await db.Books.Select(b => new { b.Id, b.IsArchived, b.Version }).Take(1).ToListAsync(ct);
        await db.BorrowRecords.Select(l => new { l.Id, l.DueDate, l.ReturnedAt }).Take(1).ToListAsync(ct);
        await db.Users.Select(u => u.Id).Take(1).ToListAsync(ct);
        return Results.Ok(new { status = "ready" });
    }
    catch { return Results.StatusCode(503); }
});
app.Run();
public partial class Program { }
