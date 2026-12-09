using System.Net;
using System.Net.Http.Json;
using LibraryApi.Data;
using LibraryApi.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LibraryApi.Tests;

public sealed class BooksTests : ApiTest
{
    [Theory]
    [InlineData("GET")]
    [InlineData("POST")]
    public async Task Books_AnonymousRequest_ReturnsUnauthorized(string method)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), "/api/books");
        if (method == "POST")
            request.Content = JsonContent.Create(new { title = "A book", author = "An author" });
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains(response.Headers.WwwAuthenticate, value => value.Scheme == "Bearer");
    }

    [Fact]
    public async Task AddBook_AdminCanCreateAndListBookButCannotSetIdOrBorrowedState()
    {
        await SignInAsAdminAsync();
        var response = await Client.PostAsJsonAsync("/api/books", new
        {
            title = " A book ", author = " An author ", id = 999, isBorrowed = true
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var created = Assert.IsType<Book>(await response.Content.ReadFromJsonAsync<Book>());
        Assert.True(created.Id > 0);
        Assert.NotEqual(999, created.Id);
        Assert.False(created.IsBorrowed);
        Assert.Equal("A book", created.Title);
        Assert.Equal("An author", created.Author);
        var listed = Assert.Single((await Client.GetFromJsonAsync<List<Book>>("/api/books"))!);
        Assert.Equal(created.Id, listed.Id);

        using var scope = Application.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False((await database.Books.SingleAsync()).IsBorrowed);
        Assert.Empty(await database.BorrowRecords.ToListAsync());
    }

    [Fact]
    public async Task GetBooks_EmptyDatabase_ReturnsEmptyCollection()
    {
        await SignInAsAdminAsync();
        Assert.Empty((await Client.GetFromJsonAsync<List<Book>>("/api/books"))!);
    }

    public static TheoryData<string?, string?> InvalidBooks => new()
    {
        { null, "An author" },
        { " ", "An author" },
        { new string('t', 201), "An author" },
        { "A book", null },
        { "A book", " " },
        { "A book", new string('a', 201) }
    };

    [Theory]
    [MemberData(nameof(InvalidBooks))]
    public async Task AddBook_InvalidInput_ReturnsBadRequestWithoutSaving(string? title, string? author)
    {
        await SignInAsAdminAsync();
        var response = await Client.PostAsJsonAsync("/api/books", new { title, author });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty((await Client.GetFromJsonAsync<List<Book>>("/api/books"))!);
    }

    [Fact]
    public async Task Books_AreSharedBetweenAuthenticatedUsers()
    {
        await SignInAsAdminAsync();
        (await Client.PostAsJsonAsync("/api/books", new { title = "Shared book", author = "An author" }))
            .EnsureSuccessStatusCode();
        using var otherClient = Application.CreateHttpsClient();
        await SignInAsync(otherClient, "another@example.org");
        Assert.Single((await otherClient.GetFromJsonAsync<List<Book>>("/api/books"))!);
    }
}
