using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using ShopfrontPlain.Data;

namespace ShopfrontPlain.Tests;

// The tests' own databases on the suite's Postgres, beside the application's, so a test never
// touches its rows. The features get one of their own: the other tests drop theirs before each
// test, which would pull it out from under a running hub.
internal static class TestDatabase
{
    public const string Tests =
        "Host=localhost;Database=shopfront_plain_tests;Username=postgres;Password=shopfront";

    public const string Features =
        "Host=localhost;Database=shopfront_plain_features;Username=postgres;Password=shopfront";

    // A context for a caller; staff, who read every order, unless the test says otherwise.
    public static ShopDbContext NewContext(
        string connectionString = Tests,
        IShopCaller? caller = null
    ) =>
        new(
            new DbContextOptionsBuilder<ShopDbContext>().UseNpgsql(connectionString).Options,
            caller ?? TestCaller.Staff
        );

    // Drops the database and makes a new one from the migrations, as the hub does: the seeded
    // catalogue, and no orders or returns.
    public static async Task Reset(string connectionString = Tests)
    {
        var db = NewContext(connectionString);
        await using (db.ConfigureAwait(false))
        {
            await db.Database.EnsureDeletedAsync().ConfigureAwait(false);
            await db
                .Database.GetService<IRelationalDatabaseCreator>()
                .CreateAsync()
                .ConfigureAwait(false);
            await ShopDatabase.MigrateAsync(db, CancellationToken.None).ConfigureAwait(false);
        }
    }

    public static async Task<int> StockOf(string sku)
    {
        var db = NewContext();
        await using (db.ConfigureAwait(false))
        {
            return await db
                .Products.Where(p => p.Sku == sku)
                .Select(p => p.Stock)
                .SingleAsync()
                .ConfigureAwait(false);
        }
    }
}
