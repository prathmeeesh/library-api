using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LibraryApi.Data;
using LibraryApi.DTOs;
using LibraryApi.Models;
using LibraryApi.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
namespace LibraryApi.Tests;

public sealed class AccountAndAdministrationTests : ApiTest
{
    [Fact]
    public async Task Profile_IsPrivateAndScopedToAuthenticatedAccount_WithActualLoanCounts()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await Client.GetAsync("/api/account")).StatusCode);
        await SignInAsync(email: "owner@example.org");
        using var scope = Application.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var owner = await db.Users.SingleAsync();
        var other = new User { Email = "other@example.org", PasswordHash = "not-a-login" };
        var book = new Book { Title = "Profile copy", Author = "Synthetic", IsBorrowed = true };
        db.AddRange(other, book, new BorrowRecord { User = owner, Book = book,
            BorrowDate = DateTime.UtcNow.AddDays(-15), DueDate = DateTime.UtcNow.AddDays(-1) });
        await db.SaveChangesAsync();
        using var response = await Client.GetAsync($"/api/account?userId={other.Id}");
        var profile = (await response.Content.ReadFromJsonAsync<AccountProfile>())!;
        Assert.Equal(owner.Id, profile.Id);
        Assert.Equal(1, profile.ActiveLoans);
        Assert.Equal(1, profile.OverdueLoans);
        Assert.Equal(2, profile.AvailableLoanSlots);
        Assert.Equal(0, profile.ReturnedLoans);
        var raw = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("password", raw.ToLowerInvariant());
        Assert.DoesNotContain(other.Email, raw);
    }

    [Fact]
    public async Task AuthorFilter_CombinesWithCategorySearchAndAvailability()
    {
        using var scope = Application.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.AddRange(new Book { Title = "Systems A", Author = "Author One", Category = "Engineering" },
            new Book { Title = "Systems B", Author = "Author Two", Category = "Engineering" },
            new Book { Title = "Systems C", Author = "Author One", Category = "Engineering", IsBorrowed = true });
        await db.SaveChangesAsync();
        var result = await Client.GetFromJsonAsync<PageResult<Book>>(
            "/api/catalogue?search=systems&author=AUTHOR%20ONE&category=Engineering&availableOnly=true");
        Assert.Equal("Systems A", Assert.Single(result!.Items).Title);
        Assert.Equal(1, result.Total);
        Assert.Equal(2, (await Client.GetFromJsonAsync<string[]>("/api/catalogue/authors"))!.Length);
        Assert.Equal(HttpStatusCode.BadRequest, (await Client.GetAsync("/api/catalogue?author=" + new string('a', 201))).StatusCode);
    }

    [Fact]
    public async Task UserAdministration_ProtectsRolesAndSecrets_RejectsSelfAndStaleChanges()
    {
        await SignInAsAdminAsync();
        using var reader = Application.CreateHttpsClient();
        await SignInAsync(reader, "managed@example.org");
        var profile = (await reader.GetFromJsonAsync<AccountProfile>("/api/account"))!;
        var admin = (await Client.GetFromJsonAsync<AccountProfile>("/api/account"))!;
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.GetAsync("/api/admin/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PutAsJsonAsync($"/api/admin/users/{profile.Id}/role",
            new { role = "Admin", expectedRole = "User" })).StatusCode);
        var listing = await Client.GetFromJsonAsync<PageResult<UserSummary>>("/api/admin/users?search=managed");
        Assert.Equal(profile.Id, Assert.Single(listing!.Items).Id);
        Assert.DoesNotContain("password", (await Client.GetStringAsync("/api/admin/users")).ToLowerInvariant());
        Assert.Equal(HttpStatusCode.NoContent, (await Client.PutAsJsonAsync($"/api/admin/users/{profile.Id}/role",
            new { role = "Admin", expectedRole = "User" })).StatusCode);
        // Promotion requires a newly issued credential; an old User token cannot gain Admin rights.
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.GetAsync("/api/admin/users")).StatusCode);
        using var scope = Application.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var promoted = await db.Users.AsNoTracking().SingleAsync(u => u.Id == profile.Id);
        reader.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            new TokenService(Options.Create(Application.Jwt)).CreateToken(promoted));
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync("/api/admin/users")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Client.PutAsJsonAsync($"/api/admin/users/{profile.Id}/role",
            new { role = "User", expectedRole = "Admin" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.GetAsync("/api/admin/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Client.PutAsJsonAsync($"/api/admin/users/{admin.Id}/role",
            new { role = "User", expectedRole = "Admin" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Client.PutAsJsonAsync($"/api/admin/users/{profile.Id}/role",
            new { role = "User", expectedRole = "Admin" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Client.PutAsJsonAsync($"/api/admin/users/{profile.Id}/role",
            new { role = "Owner", expectedRole = "User" })).StatusCode);
    }

    [Fact]
    public async Task Inventory_RestorePreservesCopyAndHistory_RequiresCurrentVersionAndAdmin()
    {
        await SignInAsAdminAsync();
        var book = (await (await Client.PostAsJsonAsync("/api/books", new { title = "Preserved copy", author = "Synthetic" }))
            .Content.ReadFromJsonAsync<Book>())!;
        Assert.Equal(HttpStatusCode.NoContent, (await Client.PostAsJsonAsync($"/api/books/{book.Id}/archive", new { book.Version })).StatusCode);
        var archived = Assert.Single((await Client.GetFromJsonAsync<PageResult<Book>>("/api/admin/inventory?archived=true"))!.Items);
        Assert.Equal(HttpStatusCode.Conflict, (await Client.PostAsJsonAsync($"/api/books/{book.Id}/restore", new { book.Version })).StatusCode);
        using var reader = Application.CreateHttpsClient();
        await SignInAsync(reader, "inventory-reader@example.org");
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostAsJsonAsync($"/api/books/{book.Id}/restore", new { archived.Version })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Client.PostAsJsonAsync($"/api/books/{book.Id}/restore", new { archived.Version })).StatusCode);
        var restored = (await Client.GetFromJsonAsync<Book>($"/api/catalogue/{book.Id}"))!;
        Assert.Equal(book.Id, restored.Id);
        Assert.Equal(book.Title, restored.Title);
        Assert.False(restored.IsBorrowed);
        Assert.NotEqual(archived.Version, restored.Version);
    }

    [Fact]
    public async Task LoanViews_UseUtcBoundaryExcludeReturns_AndKeepOwnerScope()
    {
        var instant = new DateTimeOffset(2026, 11, 15, 12, 0, 0, TimeSpan.Zero);
        using var app = new TestApplication(clock: new FixedClock(instant));
        using var client = app.CreateHttpsClient();
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        var owner = new User { Email = "clock@example.org", Role = "Admin", PasswordHash = "not-a-login" };
        var other = new User { Email = "stranger@example.org", PasswordHash = "not-a-login" };
        db.AddRange(owner, other);
        foreach (var (title, due, returned, user) in new[] {
            ("Late", instant.AddSeconds(-1), (DateTimeOffset?)null, owner),
            ("Due now", instant, (DateTimeOffset?)null, owner),
            ("Returned", instant.AddDays(-1), (DateTimeOffset?)instant, owner),
            ("Other late", instant.AddDays(-1), (DateTimeOffset?)null, other) })
            db.Add(new BorrowRecord { User = user, Book = new Book { Title = title, Author = "Synthetic", IsBorrowed = returned is null },
                BorrowDate = instant.AddDays(-14).UtcDateTime, DueDate = due.UtcDateTime, ReturnedAt = returned?.UtcDateTime });
        await db.SaveChangesAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new TokenService(Options.Create(app.Jwt)).CreateToken(owner));
        var overdue = await client.GetFromJsonAsync<PageResult<LoanDto>>("/api/loans?status=overdue");
        Assert.Equal("Late", Assert.Single(overdue!.Items).Title);
        Assert.Equal(2, (await client.GetFromJsonAsync<PageResult<LoanDto>>("/api/loans?status=active"))!.Total);
        Assert.Equal("Returned", Assert.Single((await client.GetFromJsonAsync<PageResult<LoanDto>>("/api/loans?status=returned"))!.Items).Title);
        var admin = await client.GetFromJsonAsync<JsonElement>("/api/admin/loans?status=overdue");
        Assert.Equal(2, admin.GetProperty("total").GetInt32());
        var summary = await client.GetFromJsonAsync<JsonElement>("/api/admin/summary");
        Assert.Equal(2, summary.GetProperty("overdue").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/loans?status=invalid")).StatusCode);
    }
    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    { public override DateTimeOffset GetUtcNow() => now; }
}
