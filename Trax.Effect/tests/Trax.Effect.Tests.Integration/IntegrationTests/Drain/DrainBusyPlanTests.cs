using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Trax.Effect.Data.Services.DataContext;
using Trax.Effect.Data.Services.Drain;
using Trax.Effect.Tests.Integration.Fixtures;

namespace Trax.Effect.Tests.Integration.IntegrationTests.Drain;

/// <summary>
/// The drain's busy read finds the run an instance invoked through <c>ix_metadata_external_id</c>. The token is text
/// and <c>metadata.external_id</c> is <c>character(32)</c>; compared as they are, Postgres casts the run's column, no
/// index serves it, and every instance holding a token reads every live run: at three million runs the read did not
/// finish.
/// </summary>
[TestFixture]
[NonParallelizable]
public class DrainBusyPlanTests : TestSetup
{
    [Test]
    public async Task The_busy_instances_compare_the_token_as_a_run_id_not_the_run_column_as_text()
    {
        var context = (DbContext)DataContextFactory.Create();
        await using var contextDisposal = context.ConfigureAwait(false);

        var plan = await Explain(
            context,
            DrainStore.BusyInstances((IDataContext)context, ["Ignored.ITrain"])
        );

        plan.Should()
            .NotContain(
                "(external_id)::text",
                $"casting the run's column leaves no index for the lookup. The plan was:\n{plan}"
            )
            .And.Contain(
                "(invoke_token)::character(32)",
                $"the token is read as the run column's type, so the lookup can use ix_metadata_external_id. The plan was:\n{plan}"
            );
    }

    private static async Task<string> Explain<T>(DbContext context, IQueryable<T> query)
    {
        var command = (NpgsqlCommand)query.CreateDbCommand();
        await using var commandDisposal = command.ConfigureAwait(false);
        await context.Database.OpenConnectionAsync().ConfigureAwait(false);
        var transaction = await context.Database.BeginTransactionAsync().ConfigureAwait(false);
        await using var transactionDisposal = transaction.ConfigureAwait(false);
        command.Transaction = (NpgsqlTransaction)transaction.GetDbTransaction();

        var off = new NpgsqlCommand(
            "SET LOCAL enable_seqscan = off",
            command.Connection,
            command.Transaction
        );
        await using (off.ConfigureAwait(false))
            await off.ExecuteNonQueryAsync().ConfigureAwait(false);

        command.CommandText = "EXPLAIN " + command.CommandText;
        var lines = new List<string>();
        var reader = await command.ExecuteReaderAsync().ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
            while (await reader.ReadAsync().ConfigureAwait(false))
                lines.Add(reader.GetString(0));

        return string.Join('\n', lines);
    }
}
