using System.Security.Claims;
using LibraryApi.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
namespace LibraryApi.Security;
public sealed class CurrentAdminRequirement : IAuthorizationRequirement { }
public sealed class CurrentAdminHandler(AppDbContext db) : AuthorizationHandler<CurrentAdminRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, CurrentAdminRequirement requirement)
    {
        if (context.User.IsInRole("Admin") && int.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
            && await db.Users.AsNoTracking().AnyAsync(user => user.Id == id && user.Role == "Admin"))
            context.Succeed(requirement);
    }
}
