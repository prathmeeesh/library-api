using System.Net;
using LibraryApi.Data;
using LibraryApi.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
namespace LibraryApi.Tests;

public sealed class PublicDemoBoundaryTests
{
    [Fact]
    public async Task Demo_RejectsUnusualMethodsAndOverrideHeaders_WithoutCreatingData()
    {
        using var app = new TestApplication(new() { ["Demo:ReadOnly"] = "true" });
        using var client = app.CreateHttpsClient();
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        foreach (var method in new[] { "POST", "PUT", "PATCH", "DELETE", "OPTIONS", "TRACE" })
        foreach (var path in new[] { "/api/catalogue", "/api/session/", "/API/BOOKS/1", "/api/auth/register", "/api/admin/users/1/role" })
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), path);
            request.Headers.Add("X-HTTP-Method-Override", "GET");
            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.False(response.Headers.Contains("Set-Cookie"));
            Assert.Contains("read-only", await response.Content.ReadAsStringAsync());
        }
        Assert.Empty(await db.Users.ToListAsync());
        Assert.Empty(await db.Books.ToListAsync());
        Assert.Empty(await db.BorrowRecords.ToListAsync());
    }

    [Fact]
    public async Task Demo_AllowsOnlyReviewedReadEndpoints_RegardlessOfRouteSpelling()
    {
        using var app = new TestApplication(new() { ["Demo:ReadOnly"] = "true" }, "Production");
        using var client = app.CreateHttpsClient();
        using var scope = app.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureCreatedAsync();
        foreach (var path in new[] { "/API/CATALOGUE/", "/api/catalogue/authors", "/api/catalogue/categories", "/API/SESSION/" })
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(path)).StatusCode);
        foreach (var path in new[] { "/api/catalogue/internal-export", "/api/session/unknown", "/api/account", "/api/admin/users" })
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/catalogue/99999")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/swagger/v1/swagger.json")).StatusCode);
    }

    [Fact]
    public async Task Demo_UnmarkedControllerAliasOutsideApiPrefix_IsDeniedBeforeExecution()
    {
        var executed = false;
        var middleware = new ReadOnlyDemoMiddleware(_ => { executed = true; return Task.CompletedTask; });
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["Demo:ReadOnly"] = "true" }).Build();
        var context = new DefaultHttpContext();
        context.Request.Path = "/future-controller-alias";
        context.Request.Method = "GET";
        context.Response.Body = new MemoryStream();
        context.SetEndpoint(new Endpoint(_ => Task.CompletedTask,
            new EndpointMetadataCollection(new ControllerActionDescriptor()), "Synthetic routing boundary"));
        await middleware.InvokeAsync(context, config);
        Assert.False(executed);
        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("*")]
    [InlineData("*.example.org")]
    [InlineData("https://example.org")]
    [InlineData("example.org:443")]
    public void Production_RequiresExplicitHostNames(string? hosts)
    {
        using var app = new TestApplication(new() { ["AllowedHosts"] = hosts }, "Production");
        var exception = Assert.Throws<OptionsValidationException>(() => app.CreateHttpsClient());
        Assert.Contains("AllowedHosts", exception.Message);
        Assert.DoesNotContain(app.Jwt.Key, exception.Message);
    }

    [Fact]
    public void Production_RequiresIntentionalMode_AndRejectsMalformedBooleanConfiguration()
    {
        foreach (var value in new string?[] { null, "", "yes", "tru" })
        {
            using var app = new TestApplication(new() { ["Demo:ReadOnly"] = value }, "Production");
            var exception = Assert.Throws<OptionsValidationException>(() => app.CreateHttpsClient());
            Assert.Contains("Demo:ReadOnly", exception.Message);
            Assert.DoesNotContain(app.Jwt.Key, exception.Message);
        }
    }

    [Fact]
    public async Task Production_ValidConfigurationStarts_AndHostFilteringRejectsOtherHosts()
    {
        using var app = new TestApplication(new() { ["AllowedHosts"] = "localhost;folio.example.org", ["Demo:ReadOnly"] = "true" }, "Production");
        using var client = app.CreateHttpsClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health");
        request.Headers.Host = "untrusted.example.org";
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(request)).StatusCode);
    }
}
