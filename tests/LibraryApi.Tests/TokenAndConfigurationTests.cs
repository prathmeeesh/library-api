using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LibraryApi.Configuration;
using LibraryApi.Models;
using LibraryApi.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace LibraryApi.Tests;

public sealed class TokenTests : ApiTest
{
    [Fact]
    public async Task Books_TokenFromRetiredKeyIsRejected_AndCurrentKeyIsAccepted()
    {
        var retiredSettings = new JwtSettings
        {
            Key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64)),
            Issuer = Application.Jwt.Issuer,
            Audience = Application.Jwt.Audience
        };
        var user = new User { Id = 1, Email = "reader@example.org", Role = "User" };
        var retiredToken = new TokenService(Options.Create(retiredSettings)).CreateToken(user);
        var currentToken = new TokenService(Options.Create(Application.Jwt)).CreateToken(user);

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", retiredToken);
        using var retiredResponse = await Client.GetAsync("/api/books");
        Assert.Equal(HttpStatusCode.Unauthorized, retiredResponse.StatusCode);

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", currentToken);
        using var currentResponse = await Client.GetAsync("/api/books");
        Assert.Equal(HttpStatusCode.OK, currentResponse.StatusCode);
    }

    [Theory]
    [InlineData("wrong-signature")]
    [InlineData("expired")]
    [InlineData("wrong-issuer")]
    [InlineData("wrong-audience")]
    [InlineData("wrong-algorithm")]
    [InlineData("unsigned")]
    [InlineData("missing-expiry")]
    [InlineData("malformed")]
    public async Task Books_InvalidBearerToken_ReturnsUnauthorized(string invalidity)
    {
        var key = invalidity == "wrong-signature"
            ? Convert.ToBase64String(RandomNumberGenerator.GetBytes(64)) : Application.Jwt.Key;
        var credentials = invalidity == "unsigned" ? null : new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)),
            invalidity == "wrong-algorithm" ? SecurityAlgorithms.HmacSha384 : SecurityAlgorithms.HmacSha256);
        var jwt = new JwtSecurityToken(
            issuer: invalidity == "wrong-issuer" ? "DifferentIssuer" : Application.Jwt.Issuer,
            audience: invalidity == "wrong-audience" ? "DifferentAudience" : Application.Jwt.Audience,
            expires: invalidity == "missing-expiry" ? null
                : invalidity == "expired" ? DateTime.UtcNow.AddMinutes(-5) : DateTime.UtcNow.AddMinutes(5),
            signingCredentials: credentials);
        var token = invalidity == "malformed" ? "not-a-jwt" : new JwtSecurityTokenHandler().WriteToken(jwt);
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Client.GetAsync("/api/books")).StatusCode);
    }
}

public sealed class ConfigurationTests
{
    public static TheoryData<string> RejectedSigningKeys => new()
    {
        new string('a', 32),
        new string(' ', 40),
        "change-me-before-running-this-application",
        "replace_me_with_a_random_signing_key",
        "your-secret-key-that-is-at-least-32-bytes",
        "a-public-placeholder-is-not-a-secret-key",
        "<provide-a-new-random-signing-key-here>",
        "${UNRESOLVED_JWT_SIGNING_KEY_VARIABLE}",
        "abcDEF0123456789abcDEF0123456789\n",
        "abcDEF0123456789abcDEF0123456789\0",
        "abcDEF0123456789abcDEF0123456789\uD800",
        new string('a', 30) + "b"
    };

    [Theory]
    [MemberData(nameof(RejectedSigningKeys))]
    public void Startup_PlaceholderOrMalformedKey_FailsWithoutExposingTheValue(string key)
    {
        using var application = new TestApplication(new() { ["Jwt:Key"] = key });
        var exception = Assert.Throws<OptionsValidationException>(() => application.CreateHttpsClient());

        Assert.Contains("Jwt:Key", exception.Message);
        Assert.DoesNotContain(key, exception.Message);
        Assert.DoesNotContain(application.Jwt.Key, exception.Message);
    }

    [Theory]
    [InlineData("Testing")]
    [InlineData("Production")]
    public void Startup_GeneratedSigningKey_SucceedsWithoutChangingItsValue(string environment)
    {
        var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        using var application = new TestApplication(new() { ["Jwt:Key"] = key }, environment);
        using var client = application.CreateHttpsClient();

        Assert.Equal(key, application.Services.GetRequiredService<IOptions<JwtSettings>>().Value.Key);
    }

    [Theory]
    [InlineData("Jwt:Key", "")]
    [InlineData("Jwt:Key", "short")]
    [InlineData("Jwt:Issuer", "")]
    [InlineData("Jwt:Audience", "")]
    [InlineData("ConnectionStrings:Default", "")]
    public void Startup_MissingOrWeakConfiguration_FailsWithoutExposingValues(string name, string value)
    {
        using var application = new TestApplication(new() { [name] = value });
        var exception = Assert.Throws<OptionsValidationException>(() => application.CreateHttpsClient());
        Assert.Contains(name, exception.Message);
        Assert.DoesNotContain(application.Jwt.Key, exception.Message);
    }

    [Fact]
    public async Task Swagger_OnlyBookOperationsRequireBearerAuthentication()
    {
        using var application = new TestApplication(environment: "Development");
        using var client = application.CreateHttpsClient();
        using var document = JsonDocument.Parse(await client.GetStringAsync("/swagger/v1/swagger.json"));
        var paths = document.RootElement.GetProperty("paths");
        foreach (var endpoint in new[] { "/api/auth/register", "/api/auth/login" })
        {
            var operation = paths.GetProperty(endpoint).GetProperty("post");
            Assert.True(!operation.TryGetProperty("security", out var security) || security.GetArrayLength() == 0);
        }
        foreach (var method in new[] { "get", "post" })
        {
            var security = paths.GetProperty("/api/Books").GetProperty(method).GetProperty("security");
            Assert.True(security[0].TryGetProperty("Bearer", out _));
        }
    }

    [Fact]
    public async Task Swagger_IsUnavailableOutsideDevelopment()
    {
        using var application = new TestApplication(environment: "Production");
        using var client = application.CreateHttpsClient();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/swagger/v1/swagger.json")).StatusCode);
    }
}
