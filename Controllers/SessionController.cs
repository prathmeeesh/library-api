using System.Security.Claims;
using LibraryApi.Data;
using LibraryApi.DTOs;
using LibraryApi.Security;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
namespace LibraryApi.Controllers;
[ApiController, Route("api/session")]
public sealed class SessionController(AppDbContext db, IAntiforgery antiforgery, IConfiguration configuration) : ControllerBase
{
    [HttpGet, AllowAnonymous, DemoRead]
    public IActionResult Current()
    {
        Response.Headers.CacheControl = "no-store";
        var readOnlyDemo = configuration.GetValue<bool>("Demo:ReadOnly");
        if (readOnlyDemo)
            return Ok(new { authenticated = false, email = (string?)null, isAdmin = false, csrfToken = (string?)null, readOnlyDemo, registrationOpen = false, demoReader = false });
        var registrationOpen = !configuration.GetValue<bool>("Demo:DisableRegistration");
        return Ok(new { authenticated = User.Identity?.IsAuthenticated == true,
            email = User.Identity?.IsAuthenticated == true ? User.Identity.Name : null,
            isAdmin = User.IsInRole("Admin"), csrfToken = antiforgery.GetAndStoreTokens(HttpContext).RequestToken, readOnlyDemo, registrationOpen,
            demoReader = DemoReaderEmail() is not null });
    }
    [HttpPost("login"), AllowAnonymous, EnableRateLimiting("auth")]
    public async Task<IActionResult> Login(LoginDto dto, CancellationToken ct)
    {
        var email = dto.Email.Trim().ToLowerInvariant();
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Email == email, ct);
        if (user is null || !BCrypt.Net.BCrypt.Verify(dto.Password, user.PasswordHash))
            return Unauthorized("Invalid credentials");
        await SignIn(user);
        return Ok(new { authenticated = true });
    }
    // One-click entry to the shared synthetic reader on a writable demo with registration closed.
    // The account is named in host configuration; no password reaches the browser or source control.
    [HttpPost("demo-reader"), AllowAnonymous, EnableRateLimiting("auth")]
    public async Task<IActionResult> DemoReader(CancellationToken ct)
    {
        if (DemoReaderEmail() is not { } email) return NotFound();
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Email == email, ct);
        if (user is null) return NotFound();
        if (user.Role != "User")
            return StatusCode(StatusCodes.Status403Forbidden, new { title = "The demo account must be an ordinary reader." });
        await SignIn(user);
        return Ok(new { authenticated = true });
    }
    private string? DemoReaderEmail() =>
        !configuration.GetValue<bool>("Demo:ReadOnly") && configuration.GetValue<bool>("Demo:DisableRegistration")
        && configuration["Demo:ReaderEmail"] is { } email && !string.IsNullOrWhiteSpace(email) ? email.Trim().ToLowerInvariant() : null;
    private Task SignIn(LibraryApi.Models.User user)
    {
        var identity = new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Name, user.Email), new Claim(ClaimTypes.Role, user.Role) }, "Browser");
        return HttpContext.SignInAsync("Browser", new ClaimsPrincipal(identity), new AuthenticationProperties { IsPersistent = false });
    }
    [HttpPost("logout"), Authorize]
    public async Task<IActionResult> Logout()
    { await HttpContext.SignOutAsync("Browser"); return NoContent(); }
}
