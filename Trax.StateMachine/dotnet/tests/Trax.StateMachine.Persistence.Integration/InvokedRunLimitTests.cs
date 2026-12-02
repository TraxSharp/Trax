using System.Globalization;
using System.Text.Json.Nodes;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Trax.Core.Decisions;
using Trax.Core.Extensions;
using Trax.Effect.Data.Services.DataContext;
using Trax.Effect.Enums;
using Trax.StateMachine.Persistence.Decisions;
using Trax.StateMachine.Persistence.Integration.Fakes;
using Trax.StateMachine.Persistence.Integration.Fixtures;

namespace Trax.StateMachine.Persistence.Integration;

/// <summary>
/// The invoked-run cap counts a user's live runs on every invoking write, so its count by starter must read the index
/// migration 083 built for it rather than the older ones, and a user owner it cannot count is refused, never let past.
/// </summary>
[TestFixture]
[Property("adr", Adr)]
public class InvokedRunLimitTests
{
    private const string Adr =
        "Trax.Docs/adr/0051-only-the-caller-who-started-a-run-may-follow-its-progress.md";

    [Test]
    public async Task The_starter_count_uses_its_index()
    {
        using var host = InstanceHost.Create(StoreProvider.Postgres);
        using var scope = host.Scope();
        var context = scope.ServiceProvider.GetRequiredService<IDataContext>();

        var plan = await Explain(
            (DbContext)context,
            InvokeOutbox.LiveRunsStartedBy(context, new string('a', 64))
        );

        plan.Should().Contain("ix_metadata_live_invoked_starter", plan);
    }

    [TestCase("a")]
    [TestCase(null)]
    public async Task The_decision_count_uses_its_index(string? starter)
    {
        using var host = InstanceHost.Create(StoreProvider.Postgres);
        using var scope = host.Scope();
        var context = scope.ServiceProvider.GetRequiredService<IDataContext>();

        var plan = await Explain(
            (DbContext)context,
            DecisionBudget.Asked(
                context,
                starter is null ? null : new string(starter[0], 64),
                new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc)
            )
        );

        plan.Should().Contain("ix_work_queue_invoked_train_starter", plan);
    }

    [TestCase(StoreProvider.Postgres, null)]
    [TestCase(StoreProvider.Postgres, " ")]
    [TestCase(StoreProvider.Sqlite, "")]
    public async Task A_user_owner_with_no_starter_does_not_skip_the_cap(
        StoreProvider provider,
        string? userKey
    )
    {
        using var host = InstanceHost.Create(provider);
        using var scope = host.Scope();
        var services = scope.ServiceProvider;
        var context = services.GetRequiredService<IDataContext>();

        var refused = await services
            .GetRequiredService<InvokeOutbox>()
            .OverLimit(
                context,
                new DraftOwner(SnapshotOwnerKind.User, userKey),
                leavingToken: null,
                int.MaxValue,
                CancellationToken.None
            );

        refused
            .Should()
            .NotBeNull("a user owner whose key names nobody cannot be counted, so it is refused");
        refused.NotNull().Code.Should().Be(InvokeOutbox.Forbidden);
    }

    [TestCase(StoreProvider.Postgres)]
    [TestCase(StoreProvider.Sqlite)]
    public async Task A_decision_is_held_to_its_owners_live_run_cap(StoreProvider provider)
    {
        var dir = await TicketMachines.Write();
        try
        {
            var launcher = new RecordingLauncher();
            using var host = InstanceHost.Create(
                provider,
                launcher: launcher,
                options: o => o.ServeFeatures(dir),
                services: s => s.AddKeyedSingleton<IDecider>("default", new ScriptedDecider())
            );
            var user = $"rider-{Guid.NewGuid():N}";
            for (var i = 0; i < BuiltMachine<DeskState, DeskTrigger>.DefaultInvokedRunLimit; i++)
                await IrMachineHostTests.SendTicket(
                    host,
                    user,
                    "ticket " + i.ToString(CultureInfo.InvariantCulture)
                );

            using var scope = host.Scope();
            var service = host.Service(scope, "ticket");
            var id = (
                await service.Start(DeskRoles.Client(user), new JsonObject(), requestId: "s1")
            )
                .Should()
                .BeOfType<StartOutcome.Started>()
                .Subject.Id;
            var refused = await service.Advance(
                DeskRoles.Client(user),
                id,
                "Send",
                new JsonObject { ["message"] = "one too many" },
                requestId: "a1"
            );

            refused
                .Should()
                .BeOfType<AdvanceOutcome.Rejected>()
                .Which.Reason.Should()
                .Be(InvokeOutbox.LimitReached, "a decision is an invoked run, counted as any is");
            launcher
                .Launches.Should()
                .HaveCount(BuiltMachine<DeskState, DeskTrigger>.DefaultInvokedRunLimit);
            (
                await IrMachineHostTests.SendTicket(
                    host,
                    $"rider-{Guid.NewGuid():N}",
                    "another owner"
                )
            )
                .Should()
                .NotBeEmpty("another owner has a cap of their own");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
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
