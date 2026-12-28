using Microsoft.EntityFrameworkCore;

namespace ShopfrontPlain.Tests;

// What a plain app can hold itself to of Shopfront's guards: the model the code reads matches the
// schema the SQL migrations make.
[TestFixture]
public class ArchitectureGuards
{
    [SetUp]
    public Task ResetTheDatabase() => TestDatabase.Reset();

    [Test]
    public async Task Model_EveryColumnItReads_IsInTheMigratedSchema()
    {
        await using var db = TestDatabase.NewContext();
        var columns = (
            await db
                .Database.SqlQuery<string>(
                    $"""
                    SELECT table_name || '.' || column_name AS "Value"
                    FROM information_schema.columns WHERE table_schema = 'shop'
                    """
                )
                .ToListAsync()
        ).ToHashSet(StringComparer.Ordinal);

        var modelled = db
            .Model.GetEntityTypes()
            .SelectMany(e =>
                e.GetProperties()
                    // Postgres's row version, a system column of every table.
                    .Where(p => !string.Equals(p.GetColumnName(), "xmin", StringComparison.Ordinal))
                    .Select(p => $"{e.GetTableName()}.{p.GetColumnName()}")
            );

        modelled.Should().BeSubsetOf(columns);
    }
}
