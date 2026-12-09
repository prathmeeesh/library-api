using System.Net;
using System.Net.Http.Json;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using LibraryApi.Data;
using LibraryApi.DTOs;
using LibraryApi.Models;
using LibraryApi.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
namespace LibraryApi.Tests;

public sealed class DemoAndReadinessTests
{
    [Fact]
    public async Task ClosedRegistration_RefusesNewAccounts_ButAPreCreatedReaderCanBorrowAndReturn()
    {
        using var app = new TestApplication(new() { ["Demo:DisableRegistration"] = "true" });
        using var client = app.CreateHttpsClient();
        var password = ApiTest.NewPassword();
        int bookId;
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Database.EnsureCreated();
            db.Users.Add(new User { Email = "demo.reader@example.org", PasswordHash = BCrypt.Net.BCrypt.HashPassword(password), Role = "User" });
            var book = new Book { Title = "Synthetic Atlas", Author = "Folio Studio", Category = "Science" };
            db.Books.Add(book);
            await db.SaveChangesAsync();
            bookId = book.Id;
        }

        using var refused = await client.PostAsJsonAsync("/api/auth/register", new { email = "visitor@example.org", password = ApiTest.NewPassword() });
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Contains("Registration is closed", await refused.Content.ReadAsStringAsync());
        using (var scope = app.Services.CreateScope())
            Assert.False(await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.AnyAsync(u => u.Email == "visitor@example.org"));

        var session = await client.GetFromJsonAsync<JsonElement>("/api/session");
        Assert.False(session.GetProperty("registrationOpen").GetBoolean());
        Assert.False(session.GetProperty("readOnlyDemo").GetBoolean());
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", session.GetProperty("csrfToken").GetString());
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/session/login", new { email = "demo.reader@example.org", password })).StatusCode);
        client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        session = await client.GetFromJsonAsync<JsonElement>("/api/session");
        Assert.True(session.GetProperty("authenticated").GetBoolean());
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", session.GetProperty("csrfToken").GetString());

        using var borrowed = await client.PostAsync($"/api/loans/books/{bookId}", null);
        Assert.Equal(HttpStatusCode.OK, borrowed.StatusCode);
        var loan = (await borrowed.Content.ReadFromJsonAsync<LoanDto>())!;
        Assert.Equal(1, (await client.GetFromJsonAsync<JsonElement>("/api/loans?status=active")).GetProperty("total").GetInt32());
        Assert.True((await client.GetFromJsonAsync<JsonElement>($"/api/catalogue/{bookId}")).GetProperty("isBorrowed").GetBoolean());
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync($"/api/loans/{loan.Id}/return", null)).StatusCode);
        Assert.Equal(0, (await client.GetFromJsonAsync<JsonElement>("/api/loans?status=active")).GetProperty("total").GetInt32());
        Assert.False((await client.GetFromJsonAsync<JsonElement>($"/api/catalogue/{bookId}")).GetProperty("isBorrowed").GetBoolean());
    }

    [Fact]
    public async Task DemoReaderButton_SignsAFreshSignedOutVisitorInAsTheOrdinaryReaderWithoutAPassword()
    {
        using var app = new TestApplication(new() { ["Demo:DisableRegistration"] = "true", ["Demo:ReaderEmail"] = " Demo.Reader@example.org " });
        int bookId;
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Database.EnsureCreated();
            // The password is never used by the button and never leaves the server.
            db.Users.Add(new User { Email = "demo.reader@example.org", PasswordHash = BCrypt.Net.BCrypt.HashPassword(ApiTest.NewPassword()), Role = "User" });
            var book = new Book { Title = "Synthetic Atlas", Author = "Folio Studio", Category = "Science" };
            db.Books.Add(book);
            await db.SaveChangesAsync();
            bookId = book.Id;
        }

        using var visitor = app.CreateHttpsClient();
        var session = await visitor.GetFromJsonAsync<JsonElement>("/api/session");
        Assert.False(session.GetProperty("authenticated").GetBoolean());
        Assert.True(session.GetProperty("demoReader").GetBoolean());
        Assert.Equal(HttpStatusCode.BadRequest, (await visitor.PostAsync("/api/session/demo-reader", null)).StatusCode);
        Assert.False((await visitor.GetFromJsonAsync<JsonElement>("/api/session")).GetProperty("authenticated").GetBoolean());

        session = await visitor.GetFromJsonAsync<JsonElement>("/api/session");
        visitor.DefaultRequestHeaders.Add("X-CSRF-TOKEN", session.GetProperty("csrfToken").GetString());
        Assert.Equal(HttpStatusCode.OK, (await visitor.PostAsync("/api/session/demo-reader", null)).StatusCode);
        visitor.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        session = await visitor.GetFromJsonAsync<JsonElement>("/api/session");
        Assert.True(session.GetProperty("authenticated").GetBoolean());
        Assert.Equal("demo.reader@example.org", session.GetProperty("email").GetString());
        Assert.False(session.GetProperty("isAdmin").GetBoolean());
        visitor.DefaultRequestHeaders.Add("X-CSRF-TOKEN", session.GetProperty("csrfToken").GetString());

        using var borrowed = await visitor.PostAsync($"/api/loans/books/{bookId}", null);
        Assert.Equal(HttpStatusCode.OK, borrowed.StatusCode);
        var loan = (await borrowed.Content.ReadFromJsonAsync<LoanDto>())!;
        Assert.Equal(1, (await visitor.GetFromJsonAsync<JsonElement>("/api/loans?status=active")).GetProperty("total").GetInt32());
        Assert.Equal(HttpStatusCode.NoContent, (await visitor.PostAsync($"/api/loans/{loan.Id}/return", null)).StatusCode);
        Assert.False((await visitor.GetFromJsonAsync<JsonElement>($"/api/catalogue/{bookId}")).GetProperty("isBorrowed").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await visitor.GetAsync("/api/admin/summary")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await visitor.PostAsync("/api/session/logout", null)).StatusCode);
        Assert.False((await visitor.GetFromJsonAsync<JsonElement>("/api/session")).GetProperty("authenticated").GetBoolean());
        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.GetAsync("/api/loans")).StatusCode);
    }

    [Theory]
    [InlineData("false", "demo.reader@example.org", "User", false, HttpStatusCode.NotFound)]
    [InlineData("true", "", "User", false, HttpStatusCode.NotFound)]
    [InlineData("true", "demo.reader@example.org", "Admin", true, HttpStatusCode.Forbidden)]
    public async Task DemoReaderButton_OnlyOffersAnOrdinaryReaderOnAClosedWritableDemo(
        string disableRegistration, string readerEmail, string role, bool offered, HttpStatusCode outcome)
    {
        using var app = new TestApplication(new() { ["Demo:DisableRegistration"] = disableRegistration, ["Demo:ReaderEmail"] = readerEmail });
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Database.EnsureCreated();
            db.Users.Add(new User { Email = "demo.reader@example.org", PasswordHash = "not-a-login", Role = role });
            await db.SaveChangesAsync();
        }
        using var visitor = app.CreateHttpsClient();
        var session = await visitor.GetFromJsonAsync<JsonElement>("/api/session");
        Assert.Equal(offered, session.GetProperty("demoReader").GetBoolean());
        visitor.DefaultRequestHeaders.Add("X-CSRF-TOKEN", session.GetProperty("csrfToken").GetString());
        Assert.Equal(outcome, (await visitor.PostAsync("/api/session/demo-reader", null)).StatusCode);
        visitor.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        Assert.False((await visitor.GetFromJsonAsync<JsonElement>("/api/session")).GetProperty("authenticated").GetBoolean());
    }

    [Fact]
    public async Task ReadOnlyDemo_AllowsCatalogue_BlocksAccountsWritesAndPrivateRecords()
    {
        using var app = new TestApplication(new() { ["Demo:ReadOnly"] = "true" });
        using var client = app.CreateHttpsClient();
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/catalogue")).StatusCode);
        var session = await client.GetFromJsonAsync<JsonElement>("/api/session");
        Assert.True(session.GetProperty("readOnlyDemo").GetBoolean());
        Assert.False(session.GetProperty("authenticated").GetBoolean());
        foreach (var path in new[] { "/api/auth/register", "/api/auth/login", "/api/session/login", "/api/session/demo-reader", "/api/loans/books/1", "/api/books" })
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(path, new { email = "unused@example.org", password = ApiTest.NewPassword() })).StatusCode);
        foreach (var path in new[] { "/api/admin/summary", "/api/loans", "/api/books" })
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync("/api/books/1", new { title = "Not written" })).StatusCode);
        Assert.Empty(await db.Users.ToListAsync());
        Assert.Empty(await db.Books.ToListAsync());
    }

    [Theory]
    [InlineData("Bearer")]
    [InlineData("Browser")]
    public async Task ReadOnlyDemo_PreviouslyIssuedAdminCredentialCannotReadPrivateDataOrWrite(string scheme)
    {
        using var app = new TestApplication(new() { ["Demo:ReadOnly"] = "true" });
        using var client = app.CreateHttpsClient();
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        var admin = new User { Email = "synthetic-admin@example.org", Role = "Admin", PasswordHash = "not-a-login" };
        var borrowed = new Book { Title = "Synthetic borrowed book", Author = "Synthetic", IsBorrowed = true };
        var available = new Book { Title = "Synthetic available book", Author = "Synthetic" };
        var loan = new BorrowRecord { User = admin, Book = borrowed, BorrowDate = DateTime.UtcNow,
            DueDate = DateTime.UtcNow.AddDays(14) };
        db.AddRange(admin, borrowed, available, loan);
        await db.SaveChangesAsync();

        // Exercise a valid credential issued before a site is switched into read-only mode.
        if (scheme == "Bearer")
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
                new TokenService(Options.Create(app.Jwt)).CreateToken(admin));
        else
        {
            var identity = new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, admin.Id.ToString()),
                new Claim(ClaimTypes.Name, admin.Email), new Claim(ClaimTypes.Role, admin.Role) }, "Browser");
            var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), new AuthenticationProperties
            { IssuedUtc = DateTimeOffset.UtcNow, ExpiresUtc = DateTimeOffset.UtcNow.AddHours(1) }, "Browser");
            var cookie = scope.ServiceProvider.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
                .Get("Browser").TicketDataFormat.Protect(ticket);
            client.DefaultRequestHeaders.Add("Cookie", "__Host-LibrarySession=" + cookie);
        }

        var operations = new (HttpMethod Method, string Path, object? Body)[]
        {
            (HttpMethod.Get, "/api/admin/summary", null),
            (HttpMethod.Get, "/api/account", null),
            (HttpMethod.Get, "/api/admin/users", null),
            (HttpMethod.Get, "/api/admin/inventory", null),
            (HttpMethod.Get, "/API/ADMIN/loans", null),
            (HttpMethod.Get, "/api/loans", null),
            (HttpMethod.Head, "/api/admin/loans", null),
            (HttpMethod.Post, "/api/books", new { title = "Injected book", author = "Synthetic" }),
            (HttpMethod.Put, $"/api/books/{available.Id}", new { title = "Changed", author = "Synthetic", version = available.Version }),
            (HttpMethod.Post, $"/api/books/{available.Id}/archive", new { version = available.Version }),
            (HttpMethod.Post, $"/api/books/{available.Id}/restore", new { version = available.Version }),
            (HttpMethod.Put, $"/api/admin/users/{admin.Id}/role", new { role = "User", expectedRole = "Admin" }),
            (HttpMethod.Post, $"/api/loans/books/{available.Id}", null),
            (HttpMethod.Post, $"/api/loans/{loan.Id}/return", null),
            (HttpMethod.Post, "/api/session/logout", null)
        };
        foreach (var operation in operations)
        {
            using var request = new HttpRequestMessage(operation.Method, operation.Path);
            if (operation.Body is not null) request.Content = JsonContent.Create(operation.Body);
            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.DoesNotContain(admin.Email, await response.Content.ReadAsStringAsync());
        }
        using var sessionResponse = await client.GetAsync("/api/session");
        var session = await sessionResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(session.GetProperty("authenticated").GetBoolean());
        Assert.False(session.GetProperty("isAdmin").GetBoolean());
        Assert.Equal(JsonValueKind.Null, session.GetProperty("email").ValueKind);
        Assert.Equal(JsonValueKind.Null, session.GetProperty("csrfToken").ValueKind);
        Assert.False(sessionResponse.Headers.Contains("Set-Cookie"));

        db.ChangeTracker.Clear();
        Assert.Single(await db.Users.ToListAsync());
        Assert.Equal(2, await db.Books.CountAsync());
        var unchanged = await db.Books.SingleAsync(b => b.Id == available.Id);
        Assert.Equal(available.Title, unchanged.Title);
        Assert.Equal(available.Version, unchanged.Version);
        Assert.False(unchanged.IsArchived);
        Assert.False(unchanged.IsBorrowed);
        Assert.Null((await db.BorrowRecords.SingleAsync()).ReturnedAt);
        Assert.True((await db.Books.SingleAsync(b => b.Id == borrowed.Id)).IsBorrowed);
    }

    [Fact]
    public async Task ReadOnlyDemo_GuestSearchCategoryAvailabilityPaginationAndDetailsRemainUsable()
    {
        using var app = new TestApplication(new() { ["Demo:ReadOnly"] = "true" });
        using var client = app.CreateHttpsClient();
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        var first = new Book { Title = "Recovery A", Author = "Synthetic", Category = "Engineering" };
        var second = new Book { Title = "Recovery B", Author = "Synthetic", Category = "Engineering" };
        var archived = new Book { Title = "Recovery hidden", Author = "Synthetic", Category = "Engineering", IsArchived = true };
        db.AddRange(first, second, archived,
            new Book { Title = "Recovery borrowed", Author = "Synthetic", Category = "Engineering", IsBorrowed = true },
            new Book { Title = "Recovery other", Author = "Synthetic", Category = "Fiction" });
        await db.SaveChangesAsync();
        var page = await client.GetFromJsonAsync<PageResult<Book>>(
            "/api/catalogue?search=Recovery&category=Engineering&availableOnly=true&pageSize=1&page=2");
        Assert.Equal(2, page!.Total);
        Assert.Equal(second.Id, Assert.Single(page.Items).Id);
        Assert.Equal(second.Id, (await client.GetFromJsonAsync<Book>($"/api/catalogue/{second.Id}"))!.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/catalogue/{archived.Id}")).StatusCode);
        Assert.Contains("Engineering", (await client.GetFromJsonAsync<string[]>("/api/catalogue/categories"))!);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/ready")).StatusCode);
    }

    [Fact]
    public async Task Readiness_MissingSchemaReturnsUnavailableWithoutDetails()
    {
        using var app = new TestApplication();
        using var client = app.CreateHttpsClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
        var response = await client.GetAsync("/ready");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.DoesNotContain("Sqlite", await response.Content.ReadAsStringAsync());
    }
}
