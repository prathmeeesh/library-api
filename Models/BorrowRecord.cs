namespace LibraryApi.Models;
public class BorrowRecord
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public int BookId { get; set; }
    public DateTime BorrowDate { get; set; }
    public DateTime DueDate { get; set; }
    public DateTime? ReturnedAt { get; set; }
    public User User { get; set; } = null!;
    public Book Book { get; set; } = null!;
}
