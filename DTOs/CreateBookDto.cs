using System.ComponentModel.DataAnnotations;
namespace LibraryApi.DTOs;
public class CreateBookDto
{
    [Required, MaxLength(200)] public string Title { get; set; } = "";
    [Required, MaxLength(200)] public string Author { get; set; } = "";
    [Required, MaxLength(80)] public string Category { get; set; } = "General";
    [MaxLength(1500)] public string Description { get; set; } = "";
}
public sealed class UpdateBookDto : CreateBookDto
{
    public Guid Version { get; set; }
}
public sealed class CatalogueQuery
{
    [MaxLength(100)] public string? Search { get; set; }
    [MaxLength(80)] public string? Category { get; set; }
    [MaxLength(200)] public string? Author { get; set; }
    public bool AvailableOnly { get; set; }
    [Range(1, 10000)] public int Page { get; set; } = 1;
    [Range(1, 50)] public int PageSize { get; set; } = 12;
}
public sealed record PageResult<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);
public sealed record LoanDto(int Id, int BookId, string Title, string Author, DateTime BorrowDate,
    DateTime DueDate, DateTime? ReturnedAt);
public sealed record ArchiveBookDto(Guid Version);
