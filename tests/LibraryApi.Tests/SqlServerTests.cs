using LibraryApi.Data;
using LibraryApi.Models;
using LibraryApi.Services;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace LibraryApi.Tests;
public sealed class SqlServerFactAttribute : FactAttribute
{
    public SqlServerFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LIBRARYAPI_TEST_SQLSERVER")))
            Skip = "Set LIBRARYAPI_TEST_SQLSERVER to a disposable test server; no production database.";
    }
}
[Trait("Database", "SqlServer")]
public sealed class SqlServerTests
{
    [SqlServerFact]
    public async Task ConcurrentCrossDemotion_KeepsOneAdministratorAndRechecksTheActor() => await WithDatabase(async options =>
    {
        await using var setup = new AppDbContext(options);
        await setup.Database.MigrateAsync();
        var first = new User { Email = "first-admin@example.org", Role = "Admin", PasswordHash = "not-a-login" };
        var second = new User { Email = "second-admin@example.org", Role = "Admin", PasswordHash = "not-a-login" };
        setup.AddRange(first, second);
        await setup.SaveChangesAsync();
        async Task<int> Demote(int actor, int target)
        {
            await using var db = new AppDbContext(options);
            try
            {
                await new UserAdministrationService(db).ChangeRole(actor, target,
                    new LibraryApi.DTOs.ChangeRoleDto { Role = "User", ExpectedRole = "Admin" }, default);
                return 204;
            }
            catch (LibraryException error) { return error.Status; }
        }
        var outcomes = await Task.WhenAll(Demote(first.Id, second.Id), Demote(second.Id, first.Id));
        Assert.Equal(new[] { 204, 403 }, outcomes.Order().ToArray());
        Assert.Equal(1, await setup.Users.CountAsync(u => u.Role == "Admin"));
    });

    private static async Task WithDatabase(Func<DbContextOptions<AppDbContext>,Task> verify)
    {
        var connection = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("LIBRARYAPI_TEST_SQLSERVER"))
        { InitialCatalog = "LibraryApiTests_" + Guid.NewGuid().ToString("N") };
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(connection.ConnectionString).Options;
        await using var cleanup = new AppDbContext(options);
        try { await verify(options); }
        finally
        {
            // Only this newly allocated disposable test database may be removed.
            if (!connection.InitialCatalog.StartsWith("LibraryApiTests_",StringComparison.Ordinal)) throw new InvalidOperationException();
            SqlConnection.ClearAllPools();
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
    [SqlServerFact]
    public Task FreshMigrations_ApplyAndMatchModel() => WithDatabase(async options =>
    {
        await using var db=new AppDbContext(options);
        await db.Database.MigrateAsync();
        Assert.Equal(3,(await db.Database.GetAppliedMigrationsAsync()).Count());
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
    });
    [SqlServerFact]
    public Task ConcurrentBorrowAndReturn_ExactlyOneWinnerAndConsistentInventory() => WithDatabase(async options =>
    {
        await using var setup=new AppDbContext(options);
        await setup.Database.MigrateAsync();
        var book=new Book {Title="Concurrency",Author="Synthetic"};
        var first=new User {Email="first@example.org",PasswordHash="not-a-login"};
        var second=new User {Email="second@example.org",PasswordHash="not-a-login"};
        setup.AddRange(book,first,second);await setup.SaveChangesAsync();
        async Task<int> Borrow(int user)
        {
            await using var db=new AppDbContext(options);
            try { await new LibraryService(db,TimeProvider.System).Borrow(book.Id,user,default);return 200; }
            catch(LibraryException e){return e.Status;}
        }
        var outcomes=await Task.WhenAll(Borrow(first.Id),Borrow(second.Id));
        Assert.Equal(new[]{200,409},outcomes.Order().ToArray());
        var loan=await setup.BorrowRecords.AsNoTracking().SingleAsync();
        Assert.True((await setup.Books.AsNoTracking().SingleAsync()).IsBorrowed);
        async Task<int> Return()
        {
            await using var db=new AppDbContext(options);
            try { await new LibraryService(db,TimeProvider.System).Return(loan.Id,loan.UserId,false,default);return 204; }
            catch(LibraryException e){return e.Status;}
        }
        Assert.Equal(new[]{204,409},(await Task.WhenAll(Return(),Return())).Order().ToArray());
        Assert.NotNull((await setup.BorrowRecords.AsNoTracking().SingleAsync()).ReturnedAt);
        Assert.False((await setup.Books.AsNoTracking().SingleAsync()).IsBorrowed);
    });
    [SqlServerFact]
    public Task ConcurrentBorrowDifferentBooks_EnforcesThreeActiveLoansPerUser() => WithDatabase(async options =>
    {
        await using var setup = new AppDbContext(options);
        await setup.Database.MigrateAsync();
        var user = new User { Email = "limited@example.org", PasswordHash = "synthetic" };
        var books = Enumerable.Range(1, 4).Select(i => new Book { Title = $"Book {i}", Author = "Synthetic" }).ToArray();
        setup.Add(user); setup.AddRange(books); await setup.SaveChangesAsync();
        var service = new LibraryService(setup, TimeProvider.System);
        await service.Borrow(books[0].Id, user.Id, default);
        await service.Borrow(books[1].Id, user.Id, default);
        async Task<int> Borrow(int bookId)
        {
            await using var db = new AppDbContext(options);
            try { await new LibraryService(db, TimeProvider.System).Borrow(bookId, user.Id, default); return 200; }
            catch (LibraryException e) { return e.Status; }
        }
        Assert.Equal(new[] { 200, 409 }, (await Task.WhenAll(Borrow(books[2].Id), Borrow(books[3].Id))).Order().ToArray());
        Assert.Equal(3, await setup.BorrowRecords.CountAsync(l => l.ReturnedAt == null));
        Assert.Equal(3, await setup.Books.CountAsync(b => b.IsBorrowed));
    });
    [SqlServerFact]
    public Task RestrictedHostedLogin_BorrowsReturnsAndSerializesEachReaderWithoutUserWrites() => WithDatabase(async options =>
    {
        await using var setup = new AppDbContext(options);
        await setup.Database.MigrateAsync();
        var reader = new User { Email = "restricted-reader@example.org", PasswordHash = "synthetic" };
        var books = Enumerable.Range(1, 5).Select(i => new Book { Title = $"Restricted {i}", Author = "Synthetic" }).ToArray();
        setup.Add(reader); setup.AddRange(books); await setup.SaveChangesAsync();
        await WithRestrictedLogin(setup, async restricted =>
        {
            await using (var db = new AppDbContext(restricted))
            {
                var service = new LibraryService(db, TimeProvider.System);
                var loan = await service.Borrow(books[0].Id, reader.Id, default);
                Assert.True((await setup.Books.AsNoTracking().SingleAsync(b => b.Id == books[0].Id)).IsBorrowed);
                await service.Return(loan.Id, reader.Id, false, default);
                Assert.False((await setup.Books.AsNoTracking().SingleAsync(b => b.Id == books[0].Id)).IsBorrowed);
                await service.Borrow(books[1].Id, reader.Id, default);
                await service.Borrow(books[2].Id, reader.Id, default);
            }
            async Task<int> Borrow(int bookId)
            {
                await using var db = new AppDbContext(restricted);
                try { await new LibraryService(db, TimeProvider.System).Borrow(bookId, reader.Id, default); return 200; }
                catch (LibraryException e) { return e.Status; }
            }
            Assert.Equal(new[] { 200, 409 }, (await Task.WhenAll(Borrow(books[3].Id), Borrow(books[4].Id))).Order().ToArray());
            Assert.Equal(3, await setup.BorrowRecords.CountAsync(l => l.UserId == reader.Id && l.ReturnedAt == null));
            Assert.Equal(1, await setup.Books.CountAsync(b => (b.Id == books[3].Id || b.Id == books[4].Id) && !b.IsBorrowed));

            await using var probe = new AppDbContext(restricted);
            Assert.Equal(0, await probe.Database.SqlQuery<int>(
                $"SELECT ISNULL(HAS_PERMS_BY_NAME(N'dbo.Users', N'OBJECT', N'UPDATE', N'Role', N'COLUMN'), 0) AS [Value]").SingleAsync());
            var denied = await Assert.ThrowsAsync<SqlException>(() => probe.Users.Where(u => u.Id == reader.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(u => u.Role, "Admin")));
            Assert.Contains(denied.Number, new[] { 229, 230 });
            Assert.Equal("User", (await setup.Users.AsNoTracking().SingleAsync(u => u.Id == reader.Id)).Role);
        });
    });

    // Mirrors the hosted demo identity: read access plus only the three lending grants.
    private static async Task WithRestrictedLogin(AppDbContext owner, Func<DbContextOptions<AppDbContext>, Task> verify)
    {
        var login = "folio_app_" + Guid.NewGuid().ToString("N")[..12];
        var secret = "Aa1!" + Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var connection = new SqlConnectionStringBuilder(owner.Database.GetConnectionString())
        { IntegratedSecurity = false, UserID = login, Password = secret, Pooling = false };
        // Names and secret are generated above from GUID characters only; nothing external reaches this DDL.
        string createLogin = $"CREATE LOGIN [{login}] WITH PASSWORD = N'{secret}'", dropLogin = $"DROP LOGIN [{login}]";
        string grants = $"""
                CREATE USER [{login}] FOR LOGIN [{login}];
                ALTER ROLE db_datareader ADD MEMBER [{login}];
                GRANT VIEW DEFINITION ON SCHEMA::dbo TO [{login}];
                GRANT INSERT ON dbo.BorrowRecords TO [{login}];
                GRANT UPDATE (ReturnedAt) ON dbo.BorrowRecords TO [{login}];
                GRANT UPDATE (IsBorrowed, Version) ON dbo.Books TO [{login}];
                """;
        await owner.Database.ExecuteSqlRawAsync(createLogin);
        try
        {
            await owner.Database.ExecuteSqlRawAsync(grants);
            await verify(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(connection.ConnectionString).Options);
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await owner.Database.ExecuteSqlRawAsync(dropLogin);
        }
    }
    [SqlServerFact]
    public Task EmailMigration_DuplicateNormalizedEmailsStopsWithoutDeletingAccounts() => WithDatabase(async options =>
    {
        await using var db=new AppDbContext(options);
        var migrator=db.GetService<IMigrator>();
        await migrator.MigrateAsync("20260218000605_InitialCreate");
        await db.Database.ExecuteSqlRawAsync("INSERT INTO Users (Email,PasswordHash,Role) VALUES ('reader@example.org','synthetic','User'),(' READER@example.org ','synthetic','User')");
        var error=await Assert.ThrowsAsync<SqlException>(()=>migrator.MigrateAsync("20260908021008_EnforceUniqueUserEmails"));
        Assert.Equal(50002,error.Number);
        Assert.Equal(2,await db.Users.CountAsync());
        Assert.Single(await db.Database.GetAppliedMigrationsAsync());
    });
    [SqlServerFact]
    public Task WorkflowMigration_RejectsAmbiguousLegacyLendingState() => WithDatabase(async options =>
    {
        await using var db=new AppDbContext(options);
        var migrator=db.GetService<IMigrator>();
        await migrator.MigrateAsync("20260908021008_EnforceUniqueUserEmails");
        await db.Database.ExecuteSqlRawAsync("INSERT INTO Books (Title,Author,IsBorrowed) VALUES ('Legacy','Synthetic',1)");
        var error=await Assert.ThrowsAsync<SqlException>(()=>migrator.MigrateAsync());
        Assert.Equal(50003,error.Number);
        Assert.Equal(2,(await db.Database.GetAppliedMigrationsAsync()).Count());
    });
    [SqlServerFact]
    public Task ForeignKeysAndActiveLoanIndex_RejectInvalidWrites() => WithDatabase(async options =>
    {
        await using var db=new AppDbContext(options);
        await db.Database.MigrateAsync();
        var user=new User {Email="integrity@example.org",PasswordHash="synthetic"};
        var book=new Book {Title="Integrity",Author="Synthetic"};
        db.AddRange(user,book);await db.SaveChangesAsync();
        db.BorrowRecords.Add(new BorrowRecord{UserId=user.Id,BookId=book.Id,BorrowDate=DateTime.UtcNow,DueDate=DateTime.UtcNow.AddDays(14)});
        await db.SaveChangesAsync();
        db.BorrowRecords.Add(new BorrowRecord{UserId=user.Id,BookId=book.Id,BorrowDate=DateTime.UtcNow,DueDate=DateTime.UtcNow.AddDays(14)});
        await Assert.ThrowsAsync<DbUpdateException>(()=>db.SaveChangesAsync());
        db.ChangeTracker.Clear();
        db.BorrowRecords.Add(new BorrowRecord{UserId=user.Id,BookId=99999,BorrowDate=DateTime.UtcNow,DueDate=DateTime.UtcNow.AddDays(14)});
        await Assert.ThrowsAsync<DbUpdateException>(()=>db.SaveChangesAsync());
    });
}
