using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using LibraryApi.Data;
using LibraryApi.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LibraryApi.Tests;

public sealed class AuthenticationTests : ApiTest
{
    [Fact]
    public async Task Register_HashesPasswordAndIgnoresClientRoleAndIdentity()
    {
        var password = NewPassword();
        var response = await Client.PostAsJsonAsync("/api/auth/register", new
        {
            email = "Reader@Example.org", password, role = "Admin", id = 999, passwordHash = "client-supplied"
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain(password, await response.Content.ReadAsStringAsync());
        using var scope = Application.Services.CreateScope();
        var user = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.SingleAsync();
        Assert.Equal("reader@example.org", user.Email);
        Assert.Equal("User", user.Role);
        Assert.NotEqual(999, user.Id);
        Assert.NotEqual(password, user.PasswordHash);
        Assert.True(BCrypt.Net.BCrypt.Verify(password, user.PasswordHash));

        var login = await Client.PostAsJsonAsync("/api/auth/login", new { email = user.Email, password });
        var principal = new JwtSecurityTokenHandler().ValidateToken(
            await login.Content.ReadAsStringAsync(), Application.Jwt.CreateValidationParameters(), out _);
        Assert.Equal("User", principal.FindFirstValue(ClaimTypes.Role));
        Assert.False(principal.IsInRole("Admin"));
    }

    [Fact]
    public async Task Register_DuplicateEmailWithDifferentCase_ReturnsConflict()
    {
        var password = NewPassword();
        var first = await Client.PostAsJsonAsync("/api/auth/register", new { email = "reader@example.org", password });
        var duplicate = await Client.PostAsJsonAsync("/api/auth/register", new { email = "READER@EXAMPLE.ORG", password });

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        using var scope = Application.Services.CreateScope();
        Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.CountAsync());
    }

    public static TheoryData<string?, string?> InvalidRegistrationInputs => new()
    {
        { null, NewPassword() },
        { "", NewPassword() },
        { "not-an-email", NewPassword() },
        { "reader@example.org", null },
        { "reader@example.org", "" },
        { "reader@example.org", "too-short" },
        { "reader@example.org", new string(' ', 12) },
        { "reader@example.org", new string('a', 73) },
        { "reader@example.org", new string('\u00e9', 37) }
    };

    [Theory]
    [MemberData(nameof(InvalidRegistrationInputs))]
    public async Task Register_InvalidInput_ReturnsBadRequestWithoutSaving(string? email, string? password)
    {
        var response = await Client.PostAsJsonAsync("/api/auth/register", new { email, password });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var scope = Application.Services.CreateScope();
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.ToListAsync());
    }

    [Fact]
    public async Task Register_SamePasswordForTwoUsers_StoresDifferentSaltedHashes()
    {
        var password = NewPassword();
        foreach (var email in new[] { "first@example.org", "second@example.org" })
        {
            var response = await Client.PostAsJsonAsync("/api/auth/register", new { email, password });
            response.EnsureSuccessStatusCode();
        }
        using var scope = Application.Services.CreateScope();
        var hashes = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.Select(user => user.PasswordHash).ToListAsync();
        Assert.Equal(2, hashes.Distinct().Count());
        Assert.All(hashes, hash => Assert.True(BCrypt.Net.BCrypt.Verify(password, hash)));
    }

    [Fact]
    public async Task Login_ValidCredentials_ReturnsSignedTokenWithUserClaimsAndTwoHourExpiry()
    {
        var before = DateTime.UtcNow;
        var token = await SignInAsync();
        var principal = new JwtSecurityTokenHandler().ValidateToken(
            token, Application.Jwt.CreateValidationParameters(), out var validatedToken);
        var jwt = Assert.IsType<JwtSecurityToken>(validatedToken);

        Assert.Equal(Application.Jwt.Issuer, jwt.Issuer);
        Assert.Equal(Application.Jwt.Audience, Assert.Single(jwt.Audiences));
        Assert.Equal("reader@example.org", principal.Identity?.Name);
        Assert.Equal("User", principal.FindFirstValue(ClaimTypes.Role));
        Assert.True(int.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id) && id > 0);
        Assert.InRange(jwt.ValidTo, before.AddHours(2).AddSeconds(-1), DateTime.UtcNow.AddHours(2));
        Assert.DoesNotContain(jwt.Claims, claim => claim.Type.Contains("password", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Login_UnknownUserOrWrongPassword_ReturnsSameUnauthorizedMessage(bool existingUser)
    {
        if (existingUser)
            await SignInAsync();
        var response = await Client.PostAsJsonAsync("/api/auth/login",
            new { email = "reader@example.org", password = NewPassword() });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Invalid credentials", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Login_ExistingShortPasswordStillWorksWithStrongerRegistrationRules()
    {
        var password = NewPassword()[..8];
        using (var scope = Application.Services.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            database.Users.Add(new User
            {
                Email = "legacy@example.org", PasswordHash = BCrypt.Net.BCrypt.HashPassword(password)
            });
            await database.SaveChangesAsync();
        }
        var response = await Client.PostAsJsonAsync("/api/auth/login", new { email = "LEGACY@example.org", password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Users_DuplicateEmailIsAlsoRejectedByDatabaseConstraint()
    {
        await SignInAsync();
        using var scope = Application.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        database.Users.Add(new User { Email = "reader@example.org", PasswordHash = "not-a-credential" });
        await Assert.ThrowsAsync<DbUpdateException>(() => database.SaveChangesAsync());
    }
}
