using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using LibraryApi.Data;
using LibraryApi.DTOs;
using LibraryApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
namespace LibraryApi.Controllers;
[ApiController, Route("api/admin"), Authorize(Policy = "Admin")]
public sealed class AdminController(AppDbContext db, TimeProvider clock, LibraryService library,
    UserAdministrationService users) : ControllerBase
{
    [HttpGet("summary")] public async Task<IActionResult> Summary(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return Ok(new { books = await db.Books.CountAsync(ct), archived = await db.Books.CountAsync(b => b.IsArchived, ct),
            activeLoans = await db.BorrowRecords.CountAsync(l => l.ReturnedAt == null, ct),
            overdue = await db.BorrowRecords.CountAsync(l => l.ReturnedAt == null && l.DueDate < now, ct),
            availableCopies = await db.Books.CountAsync(b => !b.IsArchived && !b.IsBorrowed, ct),
            users = await db.Users.CountAsync(ct), returnedLoans = await db.BorrowRecords.CountAsync(l => l.ReturnedAt != null, ct) });
    }
    [HttpGet("loans")]
    public async Task<IActionResult> Loans([FromQuery] LoanQuery query, CancellationToken ct)
    {
        var loans = library.FilterLoans(db.BorrowRecords.AsNoTracking(), query.Status);
        return Ok(new { total = await loans.CountAsync(ct), page = query.Page, pageSize = 20,
            items = await loans.OrderByDescending(l => l.Id).Skip((query.Page - 1) * 20).Take(20)
                .Select(l => new { l.Id, l.BookId, title = l.Book.Title, borrower = l.User.Email, l.BorrowDate, l.DueDate, l.ReturnedAt }).ToListAsync(ct) });
    }
    [HttpGet("inventory")]
    public async Task<IActionResult> Inventory([FromQuery] InventoryQuery query, CancellationToken ct)
    {
        var books = db.Books.AsNoTracking().Where(b => b.IsArchived == query.Archived);
        return Ok(new { total = await books.CountAsync(ct), page = query.Page, pageSize = 20,
            items = await books.OrderBy(b => b.Title).ThenBy(b => b.Id).Skip((query.Page - 1) * 20).Take(20).ToListAsync(ct) });
    }
    [HttpGet("users")]
    public async Task<IActionResult> Users([FromQuery] UserQuery query, CancellationToken ct)
    {
        var accounts = db.Users.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim().ToLowerInvariant();
            accounts = accounts.Where(u => u.Email.Contains(search));
        }
        return Ok(new PageResult<UserSummary>(await accounts.OrderBy(u => u.Email).ThenBy(u => u.Id)
            .Skip((query.Page - 1) * 20).Take(20).Select(u => new UserSummary(u.Id, u.Email, u.Role,
                db.BorrowRecords.Count(l => l.UserId == u.Id && l.ReturnedAt == null),
                db.BorrowRecords.Count(l => l.UserId == u.Id))).ToListAsync(ct), await accounts.CountAsync(ct), query.Page, 20));
    }
    [HttpPut("users/{id:int}/role")]
    public async Task<IActionResult> ChangeRole(int id, ChangeRoleDto dto, CancellationToken ct)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actor)) return Unauthorized();
        await users.ChangeRole(actor, id, dto, ct);
        return NoContent();
    }
}
