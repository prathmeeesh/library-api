using System.Net;
using System.Net.Http.Json;
using LibraryApi.Data;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
namespace LibraryApi.Tests;

public sealed class TransportTests
{
    [Fact]
    public void SecureAntiforgeryConfiguration_ExplainsHistoricalHttpSessionFailure()
    {
        using var app = new TestApplication();
        using var scope = app.Services.CreateScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        context.Request.Scheme = "http";
        var exception = Assert.Throws<InvalidOperationException>(() =>
            scope.ServiceProvider.GetRequiredService<IAntiforgery>().GetAndStoreTokens(context));
        Assert.Contains("SecurePolicy", exception.Message);
        Assert.Contains("SSL", exception.Message);
    }

    [Fact]
    public async Task HttpWithoutRedirectTarget_RejectsAccountsClearly_WithoutWritesOrCookies()
    {
        using var app = new TestApplication();
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions
        { BaseAddress = new Uri("http://localhost"), AllowAutoRedirect = false });
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        using var session = await client.GetAsync("/api/session");
        Assert.Equal(HttpStatusCode.BadRequest, session.StatusCode);
        Assert.Contains("Use HTTPS", await session.Content.ReadAsStringAsync());
        Assert.False(session.Headers.Contains("Set-Cookie"));
        foreach (var path in new[] { "/api/auth/register", "/api/auth/login", "/api/session/login" })
        {
            using var response = await client.PostAsJsonAsync(path, new { email = "http@example.org", password = ApiTest.NewPassword() });
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains("Use HTTPS", await response.Content.ReadAsStringAsync());
        }
        Assert.Empty(db.Users);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/catalogue")).StatusCode);
    }
}
