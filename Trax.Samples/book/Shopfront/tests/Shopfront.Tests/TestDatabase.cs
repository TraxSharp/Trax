using Microsoft.EntityFrameworkCore;
using Shopfront.Data;
using Trax.Api.Auth;

namespace Shopfront.Tests;

// The tests' own database, beside the application's, so a test never touches its rows.
internal static class TestDatabase
{
    public const string ConnectionString =
        "Host=localhost;Database=shopfront_tests;Username=postgres;Password=shopfront";

    // A context for a caller; staff, who read every order, unless the test says otherwise.
    public static ShopfrontDbContext NewContext(TraxCaller? caller = null) =>
        new(Options(ConnectionString), caller ?? TestCaller.Staff);

    // A context built with no caller, as the EF tools build it: it sees no orders.
    public static ShopfrontDbContext NobodysContext() => new(Options(ConnectionString));

    public static DbContextOptions<ShopfrontDbContext> Options(string connectionString) =>
        new DbContextOptionsBuilder<ShopfrontDbContext>().UseNpgsql(connectionString).Options;

    // Drops the database and migrates a new one, as the hub does: the seeded catalogue, and no
    // orders or runs.
    public static async Task Reset(string connectionString = ConnectionString)
    {
        var db = new ShopfrontDbContext(Options(connectionString), TestCaller.Staff);
        await using (db.ConfigureAwait(false))
        {
            await db.Database.EnsureDeletedAsync().ConfigureAwait(false);
            await db.Database.MigrateAsync().ConfigureAwait(false);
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
