using System.Security.Claims;
using LibraryApi.Data;
using LibraryApi.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
namespace LibraryApi.Controllers;

[ApiController, Route("api/account"), Authorize]
public sealed class AccountController(AppDbContext db, TimeProvider clock) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Profile(CancellationToken ct)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) return Unauthorized();
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == id, ct);
        if (user is null) return Unauthorized();
        var loans = db.BorrowRecords.Where(l => l.UserId == id);
        var active = await loans.CountAsync(l => l.ReturnedAt == null, ct);
        var now = clock.GetUtcNow().UtcDateTime;
        return Ok(new AccountProfile(user.Id, user.Email, user.Role, active,
            await loans.CountAsync(l => l.ReturnedAt != null, ct),
            await loans.CountAsync(l => l.ReturnedAt == null && l.DueDate < now, ct), Math.Max(0, 3 - active)));
    }
}
