using LibraryApi.Data;
using LibraryApi.DTOs;
using LibraryApi.Models;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using System.Data;

namespace LibraryApi.Services;
public sealed class LibraryService(AppDbContext db, TimeProvider clock)
{
    public async Task<PageResult<Book>> Catalogue(CatalogueQuery query, CancellationToken ct)
    {
        var books = db.Books.AsNoTracking().Where(book => !book.IsArchived);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim().ToLowerInvariant();
            books = books.Where(book => book.Title.ToLower().Contains(search) || book.Author.ToLower().Contains(search));
        }
        if (!string.IsNullOrWhiteSpace(query.Category))
            books = books.Where(book => book.Category == query.Category.Trim());
        if (!string.IsNullOrWhiteSpace(query.Author))
        {
            var author = query.Author.Trim().ToLowerInvariant();
            books = books.Where(book => book.Author.ToLower() == author);
        }
        if (query.AvailableOnly) books = books.Where(book => !book.IsBorrowed);
        var count = await books.CountAsync(ct);
        var items = await books.OrderBy(book => book.Title).ThenBy(book => book.Id)
            .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToListAsync(ct);
        return new(items, count, query.Page, query.PageSize);
    }

    public async Task<Book> Create(CreateBookDto dto, CancellationToken ct)
    {
        var book = new Book { Title = dto.Title.Trim(), Author = dto.Author.Trim(),
            Category = dto.Category.Trim(), Description = dto.Description.Trim() };
        db.Books.Add(book);
        await db.SaveChangesAsync(ct);
        return book;
    }

    public async Task Update(int id, UpdateBookDto dto, CancellationToken ct)
    {
        var updated = await db.Books.Where(book => book.Id == id && !book.IsArchived && book.Version == dto.Version)
            .ExecuteUpdateAsync(set => set.SetProperty(b => b.Title, dto.Title.Trim())
                .SetProperty(b => b.Author, dto.Author.Trim()).SetProperty(b => b.Category, dto.Category.Trim())
                .SetProperty(b => b.Description, dto.Description.Trim()).SetProperty(b => b.Version, Guid.NewGuid()), ct);
        if (updated != 1) throw new LibraryException(409, "The book changed or is unavailable. Refresh before editing.");
    }

    public async Task Archive(int id, Guid version, CancellationToken ct)
    {
        var updated = await db.Books.Where(b => b.Id == id && !b.IsArchived && !b.IsBorrowed && b.Version == version)
            .ExecuteUpdateAsync(set => set.SetProperty(b => b.IsArchived, true).SetProperty(b => b.Version, Guid.NewGuid()), ct);
        if (updated != 1) throw new LibraryException(409, "Only an available, unchanged book can be archived.");
    }

    public async Task<LoanDto> Borrow(int bookId, int userId, CancellationToken ct)
    {
        if (!await db.Users.AnyAsync(u => u.Id == userId, ct)) throw new LibraryException(401, "Sign in again.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Serialize borrowing per account as well as per book. The lock lives until commit and needs no write access to Users.
        await LockReader(userId, ct);
        if (!await db.Users.AnyAsync(u => u.Id == userId, ct)) throw new LibraryException(401, "Sign in again.");
        if (await db.BorrowRecords.CountAsync(l => l.UserId == userId && l.ReturnedAt == null, ct) >= 3)
            throw new LibraryException(409, "Return a book before borrowing another. The limit is three active loans.");
        // One atomic conditional write wins. Availability and loan insertion commit together.
        var claimed = await db.Books.Where(b => b.Id == bookId && !b.IsArchived && !b.IsBorrowed)
            .ExecuteUpdateAsync(set => set.SetProperty(b => b.IsBorrowed, true).SetProperty(b => b.Version, Guid.NewGuid()), ct);
        if (claimed != 1) throw new LibraryException(409, "This book is no longer available.");
        var now = clock.GetUtcNow().UtcDateTime;
        var loan = new BorrowRecord { UserId = userId, BookId = bookId, BorrowDate = now, DueDate = now.AddDays(14) };
        db.BorrowRecords.Add(loan);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        var book = await db.Books.AsNoTracking().SingleAsync(b => b.Id == bookId, ct);
        return new(loan.Id, book.Id, book.Title, book.Author, loan.BorrowDate, loan.DueDate, null);
    }

    private async Task LockReader(int userId, CancellationToken ct)
    {
        // SQLite serializes writers on its own; the in-memory test host shares a single connection.
        if (!db.Database.IsSqlServer()) return;
        var outcome = new SqlParameter("@outcome", SqlDbType.Int) { Direction = ParameterDirection.Output };
        await db.Database.ExecuteSqlRawAsync(
            "EXEC @outcome = sp_getapplock @Resource = @resource, @LockMode = N'Exclusive', @LockOwner = N'Transaction', @LockTimeout = 10000;",
            new object[] { outcome, new SqlParameter("@resource", SqlDbType.NVarChar, 255) { Value = $"folio-reader-{userId}" } }, ct);
        if (outcome.Value is not int granted || granted < 0)
            throw new LibraryException(409, "Another request for this account is in progress. Try again.");
    }

    public async Task Return(int loanId, int userId, bool admin, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var loan = await db.BorrowRecords.AsNoTracking()
            .SingleOrDefaultAsync(l => l.Id == loanId && (admin || l.UserId == userId), ct);
        if (loan is null) throw new LibraryException(404, "Borrowing record not found.");
        var now = clock.GetUtcNow().UtcDateTime;
        var returned = await db.BorrowRecords.Where(l => l.Id == loanId && l.ReturnedAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(l => l.ReturnedAt, now), ct);
        if (returned != 1) throw new LibraryException(409, "This book has already been returned.");
        var released = await db.Books.Where(b => b.Id == loan.BookId && b.IsBorrowed)
            .ExecuteUpdateAsync(set => set.SetProperty(b => b.IsBorrowed, false).SetProperty(b => b.Version, Guid.NewGuid()), ct);
        if (released != 1) throw new LibraryException(409, "Inventory is inconsistent; contact the administrator.");
        await transaction.CommitAsync(ct);
    }

    public async Task Restore(int id, Guid version, CancellationToken ct)
    {
        var updated = await db.Books.Where(b => b.Id == id && b.IsArchived && !b.IsBorrowed && b.Version == version)
            .ExecuteUpdateAsync(set => set.SetProperty(b => b.IsArchived, false).SetProperty(b => b.Version, Guid.NewGuid()), ct);
        if (updated != 1) throw new LibraryException(409, "Only an unchanged archived copy can be restored.");
    }

    public IQueryable<BorrowRecord> FilterLoans(IQueryable<BorrowRecord> loans, string status)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return status switch
        {
            "active" => loans.Where(l => l.ReturnedAt == null),
            "returned" => loans.Where(l => l.ReturnedAt != null),
            "overdue" => loans.Where(l => l.ReturnedAt == null && l.DueDate < now),
            _ => loans
        };
    }

    public async Task<PageResult<LoanDto>> Loans(int userId, LoanQuery query, CancellationToken ct)
    {
        var loans = FilterLoans(db.BorrowRecords.AsNoTracking().Where(l => l.UserId == userId), query.Status);
        return new(await loans.OrderByDescending(l => l.Id).Skip((query.Page - 1) * 20).Take(20)
            .Select(l => new LoanDto(l.Id, l.BookId, l.Book.Title, l.Book.Author, l.BorrowDate, l.DueDate, l.ReturnedAt)).ToListAsync(ct),
            await loans.CountAsync(ct), query.Page, 20);
    }
}
