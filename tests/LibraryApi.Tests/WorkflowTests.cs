using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LibraryApi.Data;
using LibraryApi.DTOs;
using LibraryApi.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
namespace LibraryApi.Tests;

public sealed class WorkflowTests : ApiTest
{
    private async Task<Book> NewBook()
    {
        await SignInAsAdminAsync();
        var response = await Client.PostAsJsonAsync("/api/books", new { title = "Database recovery", author = "Synthetic Author", category = "Engineering" });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<Book>())!;
    }
    [Fact]
    public async Task Catalogue_AnonymousSearchFilterPaginationAndDetail_Work()
    {
        var book = await NewBook();
        Client.DefaultRequestHeaders.Authorization = null;
        var page = await Client.GetFromJsonAsync<PageResult<Book>>("/api/catalogue?search=RECOVERY&category=Engineering&pageSize=1");
        Assert.Equal(1, page!.Total);
        Assert.Equal(book.Id, Assert.Single(page.Items).Id);
        Assert.Equal(book.Id, (await Client.GetFromJsonAsync<Book>($"/api/catalogue/{book.Id}"))!.Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await Client.GetAsync("/api/catalogue?pageSize=500")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Client.GetAsync("/api/catalogue/99999")).StatusCode);
    }
    [Fact]
    public async Task Books_OrdinaryUserCannotCreateEditArchiveOrViewAdmin()
    {
        await SignInAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await Client.PostAsJsonAsync("/api/books", new {title="Book",author="Author"})).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Client.PutAsJsonAsync("/api/books/1", new {title="Book",author="Author"})).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Client.PostAsJsonAsync("/api/books/1/archive", new {version=Guid.NewGuid()})).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Client.GetAsync("/api/admin/summary")).StatusCode);
    }
    [Fact]
    public async Task Admin_RemovedDatabaseRoleInvalidatesPrivilegedToken()
    {
        await SignInAsAdminAsync();
        using var scope = Application.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Users.SingleAsync()).Role = "User";
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await Client.GetAsync("/api/admin/summary")).StatusCode);
    }
    [Fact]
    public async Task BorrowReturn_RecordsDatesOwnershipAndAvailability_PreventsDuplicateOperations()
    {
        var book = await NewBook();
        using var reader = Application.CreateHttpsClient();
        await SignInAsync(reader,"borrower@example.org");
        var borrowed = await reader.PostAsync($"/api/loans/books/{book.Id}",null);
        Assert.Equal(HttpStatusCode.OK,borrowed.StatusCode);
        var loan = (await borrowed.Content.ReadFromJsonAsync<LoanDto>())!;
        Assert.Equal(TimeSpan.FromDays(14),loan.DueDate-loan.BorrowDate);
        Assert.Equal(HttpStatusCode.Conflict,(await reader.PostAsync($"/api/loans/books/{book.Id}",null)).StatusCode);
        Assert.Empty((await Client.GetFromJsonAsync<PageResult<Book>>("/api/catalogue?availableOnly=true"))!.Items);
        Assert.Equal(loan.Id,Assert.Single((await reader.GetFromJsonAsync<PageResult<LoanDto>>("/api/loans"))!.Items).Id);
        Assert.Empty((await Client.GetFromJsonAsync<PageResult<LoanDto>>("/api/loans"))!.Items);
        using var stranger=Application.CreateHttpsClient();
        await SignInAsync(stranger,"stranger@example.org");
        Assert.Equal(HttpStatusCode.NotFound,(await stranger.PostAsync($"/api/loans/{loan.Id}/return",null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await reader.PostAsync($"/api/loans/{loan.Id}/return",null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await reader.PostAsync($"/api/loans/{loan.Id}/return",null)).StatusCode);
        Assert.False((await Client.GetFromJsonAsync<Book>($"/api/catalogue/{book.Id}"))!.IsBorrowed);
        Assert.NotNull(Assert.Single((await reader.GetFromJsonAsync<PageResult<LoanDto>>("/api/loans"))!.Items).ReturnedAt);
    }
    [Fact]
    public async Task Borrow_LimitRejectsFourthLoan_AndReturnReleasesCapacity()
    {
        var first = await NewBook();
        var books = new List<Book> { first };
        for (var i = 0; i < 3; i++)
        {
            var response = await Client.PostAsJsonAsync("/api/books", new { title = $"Limit book {i}", author = "Synthetic" });
            books.Add((await response.Content.ReadFromJsonAsync<Book>())!);
        }
        var loans = new List<LoanDto>();
        foreach (var book in books.Take(3))
        {
            var response = await Client.PostAsync($"/api/loans/books/{book.Id}", null);
            response.EnsureSuccessStatusCode();
            loans.Add((await response.Content.ReadFromJsonAsync<LoanDto>())!);
        }
        Assert.Equal(HttpStatusCode.Conflict, (await Client.PostAsync($"/api/loans/books/{books[3].Id}", null)).StatusCode);
        Assert.False((await Client.GetFromJsonAsync<Book>($"/api/catalogue/{books[3].Id}"))!.IsBorrowed);
        Assert.Equal(HttpStatusCode.NoContent, (await Client.PostAsync($"/api/loans/{loans[0].Id}/return", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Client.PostAsync($"/api/loans/books/{books[3].Id}", null)).StatusCode);
    }
    [Fact]
    public async Task Archive_BorrowedBookRejected_AndArchivedBookCannotBeBorrowed()
    {
        var book=await NewBook();
        var loan=await (await Client.PostAsync($"/api/loans/books/{book.Id}",null)).Content.ReadFromJsonAsync<LoanDto>();
        var current=(await Client.GetFromJsonAsync<Book>($"/api/catalogue/{book.Id}"))!;
        Assert.Equal(HttpStatusCode.Conflict,(await Client.PostAsJsonAsync($"/api/books/{book.Id}/archive",new {current.Version})).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await Client.PostAsync($"/api/loans/{loan!.Id}/return",null)).StatusCode);
        current=(await Client.GetFromJsonAsync<Book>($"/api/catalogue/{book.Id}"))!;
        Assert.Equal(HttpStatusCode.NoContent,(await Client.PostAsJsonAsync($"/api/books/{book.Id}/archive",new {current.Version})).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await Client.GetAsync($"/api/catalogue/{book.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await Client.PostAsync($"/api/loans/books/{book.Id}",null)).StatusCode);
    }
    [Fact]
    public async Task Update_StaleVersionRejected_ValidVersionChangesPersist()
    {
        var book=await NewBook();
        var dto=new UpdateBookDto {Title="Updated title",Author=book.Author,Category=book.Category,Version=book.Version};
        Assert.Equal(HttpStatusCode.NoContent,(await Client.PutAsJsonAsync($"/api/books/{book.Id}",dto)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await Client.PutAsJsonAsync($"/api/books/{book.Id}",dto)).StatusCode);
        Assert.Equal(dto.Title,(await Client.GetFromJsonAsync<Book>($"/api/catalogue/{book.Id}"))!.Title);
    }
    [Fact]
    public async Task InvalidReferences_AreRejectedByDatabase()
    {
        using var scope=Application.Services.CreateScope();
        var db=scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.BorrowRecords.Add(new BorrowRecord {BookId=999,UserId=999,BorrowDate=DateTime.UtcNow,DueDate=DateTime.UtcNow.AddDays(14)});
        await Assert.ThrowsAsync<DbUpdateException>(()=>db.SaveChangesAsync());
    }
    [Fact]
    public async Task MissingBookBorrow_ReturnsSafeConflictWithRequestId()
    {
        await SignInAsync();
        var response=await Client.PostAsync("/api/loans/books/99999",null);
        Assert.Equal(HttpStatusCode.Conflict,response.StatusCode);
        var json=await response.Content.ReadAsStringAsync();
        Assert.Contains("requestId",json);
        Assert.DoesNotContain("StackTrace",json);
        Assert.True(response.Headers.Contains("X-Request-ID"));
    }
    [Fact]
    public async Task Authentication_RateLimitRejectsExcessiveAttempts()
    {
        for(var i=0;i<10;i++)
            Assert.Equal(HttpStatusCode.Unauthorized,(await Client.PostAsJsonAsync("/api/auth/login",new {email="unknown@example.org",password=NewPassword()})).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests,(await Client.PostAsJsonAsync("/api/auth/login",new {email="unknown@example.org",password=NewPassword()})).StatusCode);
    }
    [Fact]
    public async Task BrowserSession_RequiresCsrf_UsesSecureCookie_AndLogsOut()
    {
        var password=NewPassword();
        (await Client.PostAsJsonAsync("/api/auth/register",new {email="browser@example.org",password})).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest,(await Client.PostAsJsonAsync("/api/session/login",new {email="browser@example.org",password})).StatusCode);
        var session=await Client.GetFromJsonAsync<JsonElement>("/api/session");
        Client.DefaultRequestHeaders.Add("X-CSRF-TOKEN",session.GetProperty("csrfToken").GetString());
        var login=await Client.PostAsJsonAsync("/api/session/login",new {email="browser@example.org",password});
        Assert.Equal(HttpStatusCode.OK,login.StatusCode);
        var cookie=Assert.Single(login.Headers.GetValues("Set-Cookie"),value=>value.StartsWith("__Host-LibrarySession="));
        Assert.Contains("secure",cookie.ToLowerInvariant());Assert.Contains("httponly",cookie.ToLowerInvariant());
        Client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        Assert.Equal(HttpStatusCode.BadRequest,(await Client.PostAsync("/api/session/logout",null)).StatusCode);
        session=await Client.GetFromJsonAsync<JsonElement>("/api/session");
        Assert.True(session.GetProperty("authenticated").GetBoolean());
        Client.DefaultRequestHeaders.Add("X-CSRF-TOKEN",session.GetProperty("csrfToken").GetString());
        Assert.Equal(HttpStatusCode.NoContent,(await Client.PostAsync("/api/session/logout",null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,(await Client.GetAsync("/api/loans")).StatusCode);
    }
    [Fact]
    public async Task HealthAndReadiness_RespondWithoutPrivateConfiguration()
    {
        Assert.Equal(HttpStatusCode.OK,(await Client.GetAsync("/health")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await Client.GetAsync("/ready")).StatusCode);
    }
}
