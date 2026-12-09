using LibraryApi.Data;
using LibraryApi.Models;
using Microsoft.EntityFrameworkCore;

namespace LibraryApi.Services;

public static class MaintenanceCommands
{
    public static async Task Run(IServiceProvider services, IConfiguration configuration, string command)
    {
        if (!configuration.GetValue<bool>("Maintenance:AllowChanges"))
            throw new InvalidOperationException("Maintenance requires an explicit Maintenance:AllowChanges opt-in.");
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if ((await db.Database.GetPendingMigrationsAsync()).Any())
            throw new InvalidOperationException("Apply reviewed migrations before maintenance.");

        if (command == "seed")
        {
            if (await db.Books.AnyAsync())
                throw new InvalidOperationException("Demo seeding requires an empty catalogue; existing data was not changed.");
            foreach (var item in Samples)
                db.Books.Add(new Book { Title = item.Title, Author = item.Author, Category = item.Category,
                    Description = item.Description + " Synthetic demonstration content created for this portfolio project." });
            await db.SaveChangesAsync();
            Console.WriteLine("Synthetic catalogue seeded. No user credentials were created.");
        }
        else if (command == "promote-admin")
        {
            var email = configuration["Maintenance:AdminEmail"]?.Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(email)) throw new InvalidOperationException("Set Maintenance:AdminEmail through protected configuration.");
            var user = await db.Users.SingleOrDefaultAsync(u => u.Email == email)
                ?? throw new InvalidOperationException("Register the intended administrator account first.");
            user.Role = "Admin";
            await db.SaveChangesAsync();
            Console.WriteLine("Existing account promoted. Sign in again to receive the updated permission.");
        }
        else throw new InvalidOperationException("Unknown maintenance command. Supported: seed, promote-admin.");
    }

    private static readonly (string Title, string Author, string Category, string Description)[] Samples =
    [
        ("A Field Guide to Curiosity", "Folio Studio", "Science", "A fictional notebook of everyday observations, small experiments and thoughtful questions."),
        ("Building Quiet Systems", "Folio Engineering", "Engineering", "A sample guide to dependable services, explicit boundaries and readable software."),
        ("The Art of Noticing", "Folio Studio", "Design", "A fictional collection about shape, light, rhythm and the details we usually pass by."),
        ("Small Worlds", "Folio Editions", "Fiction", "An invented story of a tiny bookshop, an unexpected visitor and a town learning to listen."),
        ("Database Recovery Notes", "Folio Engineering", "Engineering", "Sample notes on backups, rehearsed restores and reliable data systems."),
        ("Beyond the Garden Wall", "Folio Editions", "Fiction", "A fictional journey through an unfamiliar city, guided by a hand-drawn map."),
        ("Patterns in the Everyday", "Folio Studio", "Design", "An invented visual essay on patterns, proportion and practical creativity."),
        ("The Patient Telescope", "Folio Studio", "Science", "A sample introduction to observation, uncertainty and the night sky."),
        ("Letters from the Coast", "Folio Editions", "Fiction", "A fictional exchange of letters across a season of change."),
        ("Interfaces with Intent", "Folio Engineering", "Design", "Sample reflections on clear controls, meaningful feedback and accessible experiences."),
        ("A Practical API Notebook", "Folio Engineering", "Engineering", "Synthetic notes about contracts, validation, authentication and testing."),
        ("The Shape of a Question", "Folio Studio", "Science", "A fictional field journal about asking better questions and interpreting evidence."),
        ("The Last Reading Room", "Folio Editions", "Fiction", "An invented tale of a community protecting its shared space for stories."),
        ("Designing for Tomorrow", "Folio Studio", "Design", "A sample collection exploring repair, reuse and considerate design decisions.")
    ];
}
