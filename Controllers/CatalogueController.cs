using LibraryApi.Data;
using LibraryApi.DTOs;
using LibraryApi.Services;
using LibraryApi.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
namespace LibraryApi.Controllers;
[ApiController, Route("api/catalogue"), AllowAnonymous]
public sealed class CatalogueController(AppDbContext db, LibraryService library) : ControllerBase
{
    [HttpGet, DemoRead] public async Task<IActionResult> List([FromQuery] CatalogueQuery query, CancellationToken ct) => Ok(await library.Catalogue(query, ct));
    [HttpGet("{id:int}"), DemoRead] public async Task<IActionResult> Detail(int id, CancellationToken ct)
    {
        var book = await db.Books.AsNoTracking().SingleOrDefaultAsync(b => b.Id == id && !b.IsArchived, ct);
        return book is null ? NotFound() : Ok(book);
    }
    [HttpGet("categories"), DemoRead] public async Task<IActionResult> Categories(CancellationToken ct) =>
        Ok(await db.Books.AsNoTracking().Where(b => !b.IsArchived).Select(b => b.Category).Distinct().OrderBy(c => c).ToListAsync(ct));
    [HttpGet("authors"), DemoRead] public async Task<IActionResult> Authors(CancellationToken ct) =>
        Ok(await db.Books.AsNoTracking().Where(b => !b.IsArchived).Select(b => b.Author).Distinct().OrderBy(a => a).ToListAsync(ct));
}
