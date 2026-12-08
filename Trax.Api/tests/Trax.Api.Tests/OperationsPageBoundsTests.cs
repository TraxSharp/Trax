using System.Globalization;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NUnit.Framework;
using Trax.Api.DTOs;
using Trax.Api.GraphQL.Queries;
using Trax.Core.Extensions;
using Trax.Effect.Data.Postgres.Extensions;
using Trax.Effect.Data.Services.DataContext;
using Trax.Effect.Data.Services.IDataContextFactory;
using Trax.Effect.Extensions;
using Trax.Effect.Models.DeadLetter;
using Trax.Effect.Models.DeadLetter.DTOs;
using Trax.Effect.Models.Manifest;
using Trax.Effect.Models.Manifest.DTOs;
using Trax.Effect.Models.ManifestGroup;
using Trax.Effect.Models.Metadata;
using Trax.Effect.Models.Metadata.DTOs;
using Trax.Effect.Models.WorkQueue;
using Trax.Effect.Models.WorkQueue.DTOs;
using Trax.Mediator.Services.TrainDiscovery;
using Trax.Mediator.Services.TrainExecution;
using Trax.Scheduler.Configuration;
using Trax.Scheduler.Services.Operations;

namespace Trax.Api.Tests;

/// <summary>
/// Every paged read on the operations surface clamps <c>take</c> to 1 through
/// <see cref="OperationsPageBounds.MaxPageSize"/>, treats a negative <c>skip</c> as 0, and
/// refuses a <c>skip</c> above <see cref="OperationsPageBounds.MaxSkip"/> with
/// <see cref="OperationsPageBounds.SkipTooDeepCode"/>. The table is seeded with one row more than the cap, so a request for more returns exactly
/// the cap. Shares <c>trax_api_operations</c> with <see cref="OperationsQueriesTests"/>: it
/// seeds once and every other fixture truncates in its own set-up. The decision is
/// <c>docs/adr/0017-an-operations-page-is-at-most-500-rows.md</c>.
/// </summary>
[TestFixture]
[Property("adr", "docs/adr/0017-an-operations-page-is-at-most-500-rows.md")]
public class OperationsPageBoundsTests
{
    private const int Rows = OperationsPageBounds.MaxPageSize + 1;

    private static readonly string ConnectionString =
        string.Create(
            CultureInfo.InvariantCulture,
            $"Host=localhost;Port={TestPostgres.Port};Database=trax_api_operations;Username=trax;Password=trax123;"
        )
        + "Maximum Pool Size=8;Minimum Pool Size=0;Connection Idle Lifetime=30;"
        + "Timeout=30;Tcp Keepalive=true";

    private const string Adr = "docs/adr/0017-an-operations-page-is-at-most-500-rows.md";

    private static string Because(string rule) => $"{rule} (see {Adr})";

    private ServiceProvider? _provider;
    private IDataContextProviderFactory? _factory;

    private static IOperationsService OperationsOver(IDataContextProviderFactory factory) =>
        new OperationsService(
            Substitute.For<ITrainDiscoveryService>(),
            factory,
            new SchedulerConfiguration(),
            Substitute.For<ITrainExecutionService>()
        );

    private long _parentId;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTrax(t => t.AddEffects(e => e.UsePostgres(ConnectionString)));
        _provider = services.BuildServiceProvider();
        _factory = _provider.NotNull().GetRequiredService<IDataContextProviderFactory>();

        await using (var db = await _factory.NotNull().CreateDbContextAsync(default))
        {
            await ((DbContext)db).Database.ExecuteSqlRawAsync(
                "TRUNCATE TABLE trax.log, trax.work_queue, trax.dead_letter, trax.metadata, trax.manifest, trax.manifest_group, trax.snapshot_transition, trax.snapshot_draft RESTART IDENTITY CASCADE"
            );
        }

        await Seed();
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDown()
    {
        if (_provider is not null)
            await _provider.DisposeAsync();
        Npgsql.NpgsqlConnection.ClearAllPools();
    }

    private async Task Seed()
    {
        var manifest = await SeedManifests().ConfigureAwait(false);
        await SeedRunsAndLogs(manifest).ConfigureAwait(false);
        await SeedMachineInstances().ConfigureAwait(false);
    }

    private async Task SeedMachineInstances()
    {
        var db = await _factory.NotNull().CreateDbContextAsync(default).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            await ((DbContext)db)
                .Database.ExecuteSqlInterpolatedAsync(
                    $"INSERT INTO trax.snapshot_draft (id, user_key, owner_kind, machine, version, state, context, concurrency_token, created_at, updated_at) SELECT md5(g::text)::uuid, NULL, 'system'::trax.snapshot_owner_kind, 'Trax.Tests.PagedMachine', 1, 'Idle', '{{}}'::jsonb, md5(g::text || 'token')::uuid, now(), now() FROM generate_series(1, {Rows}) g"
                )
                .ConfigureAwait(false);
        }
    }

    private async Task<Manifest> SeedManifests()
    {
        Manifest manifest;
        var db = await _factory.NotNull().CreateDbContextAsync(default).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            var groups = new List<ManifestGroup>();
            for (var i = 0; i < Rows; i++)
            {
                var grp = new ManifestGroup
                {
                    Name = string.Create(CultureInfo.InvariantCulture, $"group-{i}"),
                    CreatedAt = TimeProvider.System.GetUtcNow().UtcDateTime,
                    UpdatedAt = TimeProvider.System.GetUtcNow().UtcDateTime,
                };
                groups.Add(grp);
                await db.Track(grp).ConfigureAwait(false);
            }
            await db.SaveChanges(default).ConfigureAwait(false);

            manifest = Manifest.Create(new CreateManifest { Name = typeof(PagedFakeTrain) });
            manifest.ManifestGroupId = groups[0].Id;
            await db.Track(manifest).ConfigureAwait(false);
            for (var i = 1; i < Rows; i++)
            {
                var m = Manifest.Create(new CreateManifest { Name = typeof(PagedFakeTrain) });
                m.ManifestGroupId = groups[0].Id;
                await db.Track(m).ConfigureAwait(false);
            }
            await db.SaveChanges(default).ConfigureAwait(false);
        }
        return manifest;
    }

    private async Task SeedRunsAndLogs(Manifest manifest)
    {
        var db = await _factory.NotNull().CreateDbContextAsync(default).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            var parent = Metadata.Create(
                new CreateMetadata
                {
                    Name = "Trax.X.Parent",
                    ExternalId = Guid.NewGuid().ToString("N"),
                    Input = null,
                },
                TimeProvider.System
            );
            await db.Track(parent).ConfigureAwait(false);
            await db.SaveChanges(default).ConfigureAwait(false);
            _parentId = parent.Id;

            for (var i = 0; i < Rows; i++)
            {
                await TrackChildRow(db, manifest, i).ConfigureAwait(false);
            }
            await db.SaveChanges(default).ConfigureAwait(false);

            await ((DbContext)db)
                .Database.ExecuteSqlInterpolatedAsync(
                    $"INSERT INTO trax.log (metadata_id, event_id, level, message, category) SELECT {_parentId}, g, 'information'::trax.log_level, 'msg', 'Test' FROM generate_series(1, {Rows}) g"
                )
                .ConfigureAwait(false);
        }
    }

    private async Task TrackChildRow(IDataContext db, Manifest manifest, int i)
    {
        var child = Metadata.Create(
            new CreateMetadata
            {
                Name = "Trax.X.Child",
                ExternalId = Guid.NewGuid().ToString("N"),
                Input = null,
            },
            TimeProvider.System
        );
        child.ParentId = _parentId;
        await db.Track(child).ConfigureAwait(false);

        await db.Track(
                DeadLetter.Create(
                    new CreateDeadLetter
                    {
                        Manifest = manifest,
                        Reason = string.Create(CultureInfo.InvariantCulture, $"failure-{i}"),
                        RetryCount = 3,
                    },
                    TimeProvider.System
                )
            )
            .ConfigureAwait(false);

        await db.Track(
                WorkQueue.Create(
                    new CreateWorkQueue
                    {
                        TrainName = string.Create(
                            CultureInfo.InvariantCulture,
                            $"Trax.Tests.IFake{i}"
                        ),
                    },
                    TimeProvider.System
                )
            )
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Every paged read, each named by the resolver it calls (<c>Type.Method</c>), which
    /// <see cref="Every_paged_field_is_bounded"/> holds against the resolvers that take a
    /// <c>skip</c>.
    /// </summary>
    private static IEnumerable<(string Resolver, TestCaseData Case)> Cases()
    {
        yield return Case(
            "manifests",
            $"{nameof(OperationsQueries)}.{nameof(OperationsQueries.GetManifests)}",
            (f, skip, take) =>
                new OperationsQueries().GetManifests(f, default, skip: skip, take: take)
        );
        yield return Case(
            "executions",
            $"{nameof(OperationsQueries)}.{nameof(OperationsQueries.GetExecutions)}",
            (f, skip, take) =>
                new OperationsQueries().GetExecutions(f, default, skip: skip, take: take)
        );
        yield return Case(
            "machineInstances",
            $"{nameof(OperationsQueries)}.{nameof(OperationsQueries.GetMachineInstances)}",
            (f, skip, take) =>
                new OperationsQueries().GetMachineInstances(
                    OperationsOver(f),
                    default,
                    skip: skip,
                    take: take
                )
        );
        yield return Case(
            "logs",
            $"{nameof(LogQueries)}.{nameof(LogQueries.GetLogs)}",
            (f, skip, take) =>
                new LogQueries().GetLogs(OperationsOver(f), f, default, skip: skip, take: take)
        );
        yield return Case(
            "deadLetters",
            $"{nameof(DeadLetterQueries)}.{nameof(DeadLetterQueries.GetDeadLetters)}",
            (f, skip, take) =>
                new DeadLetterQueries().GetDeadLetters(f, default, skip: skip, take: take)
        );
        yield return Case(
            "workQueues",
            $"{nameof(WorkQueueQueries)}.{nameof(WorkQueueQueries.GetWorkQueues)}",
            (f, skip, take) =>
                new WorkQueueQueries().GetWorkQueues(f, default, skip: skip, take: take)
        );
        yield return Case(
            "manifestGroups",
            $"{nameof(ManifestGroupQueries)}.{nameof(ManifestGroupQueries.GetGroups)}",
            (f, skip, take) =>
                new ManifestGroupQueries().GetGroups(f, default, skip: skip, take: take)
        );
    }

    private static IEnumerable<TestCaseData> Queries() => Cases().Select(c => c.Case);

    /// <summary>
    /// Every public resolver in Trax.Api.GraphQL that takes a <c>skip</c> is a case above, so a
    /// new paged read that forgets <see cref="OperationsPageBounds"/> fails the cases rather than
    /// passing because nothing calls it.
    /// </summary>
    [Test]
    public void Every_paged_field_is_bounded()
    {
        var covered = Cases().Select(c => c.Resolver).ToHashSet(StringComparer.Ordinal);
        var paged = typeof(OperationsQueries)
            .Assembly.GetExportedTypes()
            .SelectMany(t =>
                t.GetMethods(
                        System.Reflection.BindingFlags.Public
                            | System.Reflection.BindingFlags.Instance
                            | System.Reflection.BindingFlags.Static
                            | System.Reflection.BindingFlags.DeclaredOnly
                    )
                    .Where(m =>
                        m.GetParameters()
                            .Any(p => string.Equals(p.Name, "skip", StringComparison.Ordinal))
                    )
                    .Select(m => $"{t.Name}.{m.Name}")
            )
            .Where(r => !NotOperationsPages.Contains(r))
            .ToList();

        paged.Should().NotBeEmpty();
        paged
            .Where(r => !covered.Contains(r))
            .Should()
            .BeEmpty(
                Because(
                    "every resolver that takes skip is a case of Queries(), so its bounds are tested"
                )
            );
    }

    /// <summary>Public methods with a <c>skip</c> that are not GraphQL operations reads, each with its reason.</summary>
    private static readonly HashSet<string> NotOperationsPages = new(StringComparer.Ordinal)
    {
        // The bound itself.
        $"{nameof(OperationsPageBounds)}.{nameof(OperationsPageBounds.Skip)}",
    };

    private static (string Resolver, TestCaseData Case) Case<T>(
        string name,
        string resolver,
        Func<IDataContextProviderFactory, int, int, Task<PagedResult<T>>> query
    ) =>
        (
            resolver,
            new TestCaseData(
                new Func<
                    IDataContextProviderFactory,
                    int,
                    int,
                    Task<(int Count, int Skip, int Take)>
                >(
                    async (f, skip, take) =>
                    {
                        var page = await query(f, skip, take).ConfigureAwait(false);
                        return (page.Items.Count, page.Skip, page.Take);
                    }
                )
            ).SetArgDisplayNames(name)
        );

    [TestCaseSource(nameof(Queries))]
    public async Task Take_AboveTheCap_ReturnsAtMostTheCap(
        Func<IDataContextProviderFactory, int, int, Task<(int Count, int Skip, int Take)>> query
    )
    {
        var page = await query(_factory.NotNull(), 0, 100_000);

        page.Count.Should()
            .Be(OperationsPageBounds.MaxPageSize, Because("caps an operations page at 500 rows"));
        page.Take.Should()
            .Be(OperationsPageBounds.MaxPageSize, Because("caps an operations page at 500 rows"));
    }

    [TestCaseSource(nameof(Queries))]
    public async Task Take_ZeroOrNegative_ReturnsOneRow(
        Func<IDataContextProviderFactory, int, int, Task<(int Count, int Skip, int Take)>> query
    )
    {
        (await query(_factory.NotNull(), 0, 0))
            .Should()
            .Be((1, 0, 1), Because("clamps take to 1..500 and skip to 0 or more"));
        (await query(_factory.NotNull(), 0, -5))
            .Should()
            .Be((1, 0, 1), Because("clamps take to 1..500 and skip to 0 or more"));
    }

    [TestCaseSource(nameof(Queries))]
    public async Task Skip_Negative_IsTreatedAsZero(
        Func<IDataContextProviderFactory, int, int, Task<(int Count, int Skip, int Take)>> query
    )
    {
        (await query(_factory.NotNull(), -10, 3))
            .Should()
            .Be((3, 0, 3), Because("clamps take to 1..500 and skip to 0 or more"));
    }

    [TestCaseSource(nameof(Queries))]
    public async Task Skip_AtTheCap_IsServed(
        Func<IDataContextProviderFactory, int, int, Task<(int Count, int Skip, int Take)>> query
    )
    {
        (await query(_factory.NotNull(), OperationsPageBounds.MaxSkip, 3))
            .Should()
            .Be((0, OperationsPageBounds.MaxSkip, 3), Because("serves a skip up to the cap"));
    }

    [TestCaseSource(nameof(Queries))]
    public async Task Skip_AboveTheCap_IsRefusedWithACodePointingAtAfterId(
        Func<IDataContextProviderFactory, int, int, Task<(int Count, int Skip, int Take)>> query
    )
    {
        var act = () => query(_factory.NotNull(), OperationsPageBounds.MaxSkip + 1, 3);

        var refused = (await act.Should().ThrowAsync<HotChocolate.GraphQLException>()).Which;
        var error = refused.Errors.Should().ContainSingle().Which;
        error
            .Code.Should()
            .Be(OperationsPageBounds.SkipTooDeepCode, Because("refuses a skip above 10,000"));
        error
            .Message.Should()
            .Contain("afterId", Because("points deeper paging at the keyset cursor"));
        error
            .Extensions.Should()
            .ContainKey("maxSkip")
            .WhoseValue.Should()
            .Be(OperationsPageBounds.MaxSkip);
    }

    [Test]
    public async Task ExecutionChildren_TakeAboveTheCap_ReturnsAtMostTheCap()
    {
        var page = await new OperationsQueries().GetExecutionChildren(
            _parentId,
            _factory.NotNull(),
            default,
            take: 100_000
        );

        page.Items.Should()
            .HaveCount(
                OperationsPageBounds.MaxPageSize,
                Because("caps an operations page at 500 rows")
            );
        page.Take.Should()
            .Be(OperationsPageBounds.MaxPageSize, Because("caps an operations page at 500 rows"));
    }

    [Test]
    public async Task ExecutionChildren_TakeZero_ReturnsOneRow()
    {
        var page = await new OperationsQueries().GetExecutionChildren(
            _parentId,
            _factory.NotNull(),
            default,
            take: 0
        );

        page.Items.Should().HaveCount(1, Because("clamps take to 1..500"));
        page.Take.Should().Be(1);
    }

    private static class PagedFakeTrain;
}
