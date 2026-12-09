using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using LibraryApi.Services;
using LibraryApi.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
namespace LibraryApi.Controllers;
[ApiController, Route("api/loans"), Authorize]
public sealed class LoansController(LibraryService library, IAuthorizationService authorization) : ControllerBase
{
    private int Actor => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;
    [HttpGet] public async Task<IActionResult> Mine([FromQuery] LoanQuery query, CancellationToken ct) =>
        Ok(await library.Loans(Actor, query, ct));
    [HttpPost("books/{bookId:int}")] public async Task<IActionResult> Borrow(int bookId, CancellationToken ct) =>
        Ok(await library.Borrow(bookId, Actor, ct));
    [HttpPost("{id:int}/return")] public async Task<IActionResult> Return(int id, CancellationToken ct)
    {
        var admin = (await authorization.AuthorizeAsync(User, "Admin")).Succeeded;
        await library.Return(id, Actor, admin, ct);
        return NoContent();
    }
}
