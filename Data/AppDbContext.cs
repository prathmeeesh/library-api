using Microsoft.EntityFrameworkCore;
using LibraryApi.Models;
namespace LibraryApi.Data;
public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Book> Books => Set<Book>();
    public DbSet<BorrowRecord> BorrowRecords => Set<BorrowRecord>();
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<User>().HasIndex(user => user.Email).IsUnique();
        modelBuilder.Entity<Book>().Property(book => book.Version).IsConcurrencyToken();
        modelBuilder.Entity<Book>().HasIndex(book => new { book.IsArchived, book.Category });
        var loans = modelBuilder.Entity<BorrowRecord>();
        loans.HasOne(loan => loan.User).WithMany().HasForeignKey(loan => loan.UserId).OnDelete(DeleteBehavior.Restrict);
        loans.HasOne(loan => loan.Book).WithMany().HasForeignKey(loan => loan.BookId).OnDelete(DeleteBehavior.Restrict);
        loans.HasIndex(loan => loan.BookId).IsUnique().HasFilter("[ReturnedAt] IS NULL");
        loans.HasIndex(loan => new { loan.UserId, loan.BorrowDate });
        loans.ToTable(table =>
        {
            table.HasCheckConstraint("CK_BorrowRecords_DueDate", "[DueDate] >= [BorrowDate]");
            table.HasCheckConstraint("CK_BorrowRecords_ReturnedAt", "[ReturnedAt] IS NULL OR [ReturnedAt] >= [BorrowDate]");
        });
    }
}
