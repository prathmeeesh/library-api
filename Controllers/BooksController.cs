using LibraryApi.Data;
using LibraryApi.DTOs;
using LibraryApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
namespace LibraryApi.Controllers;
[ApiController, Route("api/[controller]"), Authorize]
public class BooksController(AppDbContext db, LibraryService library) : ControllerBase
{
    // Retains the original array response; bounded to prevent an unbounded catalogue export.
    [HttpGet]
    public async Task<IActionResult> GetBooks(CancellationToken ct) =>
        Ok(await db.Books.AsNoTracking().Where(b => !b.IsArchived).OrderBy(b => b.Id).Take(50).ToListAsync(ct));
    [HttpPost, Authorize(Policy = "Admin")]
    public async Task<IActionResult> AddBook(CreateBookDto dto, CancellationToken ct) => Ok(await library.Create(dto, ct));
    [HttpPut("{id:int}"), Authorize(Policy = "Admin")]
    public async Task<IActionResult> UpdateBook(int id, UpdateBookDto dto, CancellationToken ct)
    { await library.Update(id, dto, ct); return NoContent(); }
    [HttpPost("{id:int}/archive"), Authorize(Policy = "Admin")]
    public async Task<IActionResult> Archive(int id, ArchiveBookDto dto, CancellationToken ct)
    { await library.Archive(id, dto.Version, ct); return NoContent(); }
    [HttpPost("{id:int}/restore"), Authorize(Policy = "Admin")]
    public async Task<IActionResult> Restore(int id, ArchiveBookDto dto, CancellationToken ct)
    { await library.Restore(id, dto.Version, ct); return NoContent(); }
}
