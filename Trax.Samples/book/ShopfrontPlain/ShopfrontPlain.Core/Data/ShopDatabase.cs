using Microsoft.EntityFrameworkCore;

namespace ShopfrontPlain.Data;

// Applies the SQL files in Data/Migrations that the database has not had yet, in name order, in
// one transaction. The hub runs it at start in Development and with --migrate; the tests run it.
public static class ShopDatabase
{
    private const string Prefix = "migrations/";

    private const string Bookkeeping = """
        SELECT pg_advisory_xact_lock(7201412);
        CREATE SCHEMA IF NOT EXISTS shop;
        CREATE TABLE IF NOT EXISTS shop."Migrations" (
            "Name"      text        PRIMARY KEY,
            "AppliedAt" timestamptz NOT NULL DEFAULT now()
        );
        """;

    public static async Task MigrateAsync(ShopDbContext db, CancellationToken cancellationToken)
    {
        var transaction = await db
            .Database.BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            // The lock makes two processes starting at once take turns.
            await db
                .Database.ExecuteSqlRawAsync(Bookkeeping, cancellationToken)
                .ConfigureAwait(false);
            var applied = await db
                .Database.SqlQueryRaw<string>(
                    "SELECT \"Name\" AS \"Value\" FROM shop.\"Migrations\""
                )
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            var scripts = typeof(ShopDatabase)
                .Assembly.GetManifestResourceNames()
                .Where(n => n.StartsWith(Prefix, StringComparison.Ordinal))
                .Select(n => n[Prefix.Length..])
                .Order(StringComparer.Ordinal);
            foreach (var name in scripts.Except(applied, StringComparer.Ordinal))
            {
                var sql = await ReadAsync(Prefix + name, cancellationToken).ConfigureAwait(false);
                await db.Database.ExecuteSqlRawAsync(sql, cancellationToken).ConfigureAwait(false);
                await db
                    .Database.ExecuteSqlAsync(
                        $"INSERT INTO shop.\"Migrations\" (\"Name\") VALUES ({name})",
                        cancellationToken
                    )
                    .ConfigureAwait(false);
            }
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<string> ReadAsync(string resource, CancellationToken ct)
    {
        var stream =
            typeof(ShopDatabase).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"{resource} is not embedded.");
        await using (stream.ConfigureAwait(false))
        {
            using var reader = new StreamReader(stream);
            return await reader.ReadToEndAsync(ct).ConfigureAwait(false);
        }
    }
}
