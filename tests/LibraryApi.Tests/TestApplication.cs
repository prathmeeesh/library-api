using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using LibraryApi.Configuration;
using LibraryApi.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LibraryApi.Tests;

public sealed class TestApplication : WebApplicationFactory<Program>
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly Dictionary<string, string?> _overrides;
    private readonly string _environment;
    private readonly TimeProvider? _clock;

    public JwtSettings Jwt { get; } = new()
    {
        Key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64)),
        Issuer = "LibraryApi.Tests",
        Audience = "LibraryApi.Tests.Client"
    };

    public TestApplication(Dictionary<string, string?>? overrides = null, string environment = "Testing", TimeProvider? clock = null)
    {
        _overrides = overrides ?? new();
        _environment = environment;
        _clock = clock;
        _connection.Open();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(_environment);
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            var values = new Dictionary<string, string?>
            {
                ["Jwt:Key"] = Jwt.Key,
                ["Jwt:Issuer"] = Jwt.Issuer,
                ["Jwt:Audience"] = Jwt.Audience,
                ["ConnectionStrings:Default"] = "Data Source=:memory:",
                ["AllowedHosts"] = "localhost",
                ["Demo:ReadOnly"] = "false"
            };
            foreach (var entry in _overrides)
                values[entry.Key] = entry.Value;
            configuration.AddInMemoryCollection(values);
        });
        builder.ConfigureServices(services =>
        {
            if (_clock is not null)
            { services.RemoveAll<TimeProvider>(); services.AddSingleton(_clock); }
            services.RemoveAll<AppDbContext>();
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
            services.AddDbContext<AppDbContext>(options => options.UseSqlite(_connection));
        });
    }

    public HttpClient CreateHttpsClient() => CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false
    });

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
            _connection.Dispose();
    }
}

public abstract class ApiTest : IDisposable
{
    protected TestApplication Application { get; } = new();
    protected HttpClient Client { get; }

    protected ApiTest()
    {
        Client = Application.CreateHttpsClient();
        using var scope = Application.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureCreated();
    }

    public static string NewPassword() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(24));

    protected async Task<string> SignInAsync(HttpClient? client = null, string email = "reader@example.org")
    {
        client ??= Client;
        var password = NewPassword();
        using var registration = await client.PostAsJsonAsync("/api/auth/register", new { email, password });
        registration.EnsureSuccessStatusCode();
        using var login = await client.PostAsJsonAsync("/api/auth/login", new { email, password });
        login.EnsureSuccessStatusCode();
        var token = await login.Content.ReadAsStringAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return token;
    }

    protected async Task SignInAsAdminAsync()
    {
        await SignInAsync();
        using var scope = Application.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.SingleAsync();
        user.Role = "Admin";
        await db.SaveChangesAsync();
        var token = new LibraryApi.Services.TokenService(Microsoft.Extensions.Options.Options.Create(Application.Jwt)).CreateToken(user);
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    public void Dispose()
    {
        Client.Dispose();
        Application.Dispose();
    }
}
