using LibraryApi.Data;
using LibraryApi.DTOs;
using Microsoft.EntityFrameworkCore;
namespace LibraryApi.Services;

public sealed class UserAdministrationService(AppDbContext db)
{
    public async Task ChangeRole(int actorId, int userId, ChangeRoleDto dto, CancellationToken ct)
    {
        if (actorId == userId) throw new LibraryException(409, "Ask another administrator to change your role.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Serialize privilege changes and recheck the actor after acquiring the database lock.
        // Cross-demotion requests cannot leave the system without an administrator.
        await db.Users.Where(u => u.Role == "Admin")
            .ExecuteUpdateAsync(set => set.SetProperty(u => u.Role, u => u.Role), ct);
        if (!await db.Users.AnyAsync(u => u.Id == actorId && u.Role == "Admin", ct))
            throw new LibraryException(403, "Administrator permission is no longer available.");
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null) throw new LibraryException(404, "Account not found.");
        if (user.Role != dto.ExpectedRole) throw new LibraryException(409, "The account changed. Refresh before editing.");
        var changed = await db.Users.Where(u => u.Id == userId && u.Role == dto.ExpectedRole)
            .ExecuteUpdateAsync(set => set.SetProperty(u => u.Role, dto.Role), ct);
        if (changed != 1) throw new LibraryException(409, "The account changed. Refresh before editing.");
        await transaction.CommitAsync(ct);
    }
}
