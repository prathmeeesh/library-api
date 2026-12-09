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
            return Ok(new { authenticated = false, email = (string?)null, isAdmin = false, csrfToken = (string?)null, readOnlyDemo, registrationOpen = false });
        var registrationOpen = !configuration.GetValue<bool>("Demo:DisableRegistration");
        return Ok(new { authenticated = User.Identity?.IsAuthenticated == true,
            email = User.Identity?.IsAuthenticated == true ? User.Identity.Name : null,
            isAdmin = User.IsInRole("Admin"), csrfToken = antiforgery.GetAndStoreTokens(HttpContext).RequestToken, readOnlyDemo, registrationOpen });
    }
    [HttpPost("login"), AllowAnonymous, EnableRateLimiting("auth")]
    public async Task<IActionResult> Login(LoginDto dto, CancellationToken ct)
    {
        var email = dto.Email.Trim().ToLowerInvariant();
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Email == email, ct);
        if (user is null || !BCrypt.Net.BCrypt.Verify(dto.Password, user.PasswordHash))
            return Unauthorized("Invalid credentials");
        var identity = new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Name, user.Email), new Claim(ClaimTypes.Role, user.Role) }, "Browser");
        await HttpContext.SignInAsync("Browser", new ClaimsPrincipal(identity), new AuthenticationProperties { IsPersistent = false });
        return Ok(new { authenticated = true });
    }
    [HttpPost("logout"), Authorize]
    public async Task<IActionResult> Logout()
    { await HttpContext.SignOutAsync("Browser"); return NoContent(); }
}
