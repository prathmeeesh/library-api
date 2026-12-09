using System.ComponentModel.DataAnnotations;
namespace LibraryApi.Models;
public class Book
{
    public int Id { get; set; }
    [MaxLength(200)] public string Title { get; set; } = "";
    [MaxLength(200)] public string Author { get; set; } = "";
    public bool IsBorrowed { get; set; }
    [MaxLength(80)] public string Category { get; set; } = "General";
    [MaxLength(1500)] public string Description { get; set; } = "";
    public bool IsArchived { get; set; }
    public Guid Version { get; set; } = Guid.NewGuid();
}
