using System.ComponentModel.DataAnnotations;
namespace LibraryApi.DTOs;

public class PageQuery
{
    [Range(1, 10000)] public int Page { get; set; } = 1;
}
public sealed class LoanQuery : PageQuery
{
    [Required, RegularExpression("^(all|active|returned|overdue)$")]
    public string Status { get; set; } = "all";
}
public sealed class UserQuery : PageQuery
{
    [MaxLength(100)] public string? Search { get; set; }
}
public sealed class InventoryQuery : PageQuery
{
    public bool Archived { get; set; }
}
public sealed class ChangeRoleDto
{
    [Required, RegularExpression("^(User|Admin)$")] public string Role { get; set; } = "";
    [Required, RegularExpression("^(User|Admin)$")] public string ExpectedRole { get; set; } = "";
}
public sealed record UserSummary(int Id, string Email, string Role, int ActiveLoans, int TotalLoans);
public sealed record AccountProfile(int Id, string Email, string Role, int ActiveLoans, int ReturnedLoans,
    int OverdueLoans, int AvailableLoanSlots);
