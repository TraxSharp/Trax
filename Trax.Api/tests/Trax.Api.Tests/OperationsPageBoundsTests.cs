using System.Globalization;
using AwesomeAssertions;
using HotChocolate.Types;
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

            await ((DbContext)db)
                .Database.ExecuteSqlInterpolatedAsync(
                    $"INSERT INTO trax.junction_run (metadata_id, position, kind, name, state, started_at) SELECT {_parentId}, g, 'junction'::trax.junction_run_kind, 'Step', 'completed'::trax.junction_run_state, now() FROM generate_series(1, {Rows}) g"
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
    /// Every public resolver in Trax.Api.GraphQL that takes a page size or an offset (<c>skip</c>, <c>take</c>,
    /// <c>first</c>, <c>last</c>) is a case: one with a <c>skip</c> of <see cref="Queries"/>, one with only a size of
    /// <see cref="TakeOnlyQueries"/>. A new paged read that forgets <see cref="OperationsPageBounds"/> fails the
    /// cases rather than passing because nothing calls it.
    /// </summary>
    [Test]
    public void Every_paged_field_is_bounded()
    {
        var offset = Cases().Select(c => c.Resolver).ToHashSet(StringComparer.Ordinal);
        var sized = TakeOnlyCases().Select(c => c.Resolver).ToHashSet(StringComparer.Ordinal);
        var paged = PagedResolvers().ToList();

        paged.Should().NotBeEmpty();
        paged
            .Where(r => r.Skip && !offset.Contains(r.Name))
            .Select(r => r.Name)
            .Should()
            .BeEmpty(
                Because(
                    "every resolver that takes skip is a case of Queries(), so its bounds are tested"
                )
            );
        paged
            .Where(r => !r.Skip && !sized.Contains(r.Name))
            .Select(r => r.Name)
            .Should()
            .BeEmpty(
                Because(
                    "every resolver that takes a page size without skip is a case of TakeOnlyQueries(), so its bound is tested"
                )
            );
    }

    /// <summary>
    /// Every field under <c>operations</c>, and under every type it returns, with an <c>Int</c> argument naming a
    /// page size or an offset is either a resolver <see cref="Every_paged_field_is_bounded"/> holds to a case, or a
    /// field built through a descriptor listed in <see cref="DescriptorPagedFields"/> with the test that bounds it.
    /// </summary>
    [Test]
    public async Task Every_paged_schema_field_is_a_case()
    {
        var schema = await OperationsIsAdminOnlyTests.FullSchemaAsync().ConfigureAwait(false);
        var resolved = PagedResolvers()
            .Select(r => FieldName(r.Name[(r.Name.IndexOf('.', StringComparison.Ordinal) + 1)..]))
            .ToHashSet(StringComparer.Ordinal);

        var fields = PagedSchemaFields(schema).ToList();

        fields.Should().Contain("MachineInstanceDetail.transitions");
        fields
            .Where(f =>
                !resolved.Contains(f[(f.IndexOf('.', StringComparison.Ordinal) + 1)..])
                && !DescriptorPagedFields.ContainsKey(f)
            )
            .Should()
            .BeEmpty(
                Because(
                    "a paged field built through a descriptor names the test that bounds it in DescriptorPagedFields"
                )
            );
        DescriptorPagedFields
            .Keys.Where(f => !fields.Contains(f))
            .Should()
            .BeEmpty("an entry is removed with the field it lists");
    }

    /// <summary>Paged fields built through a descriptor, each with the test that holds its bound.</summary>
    private static readonly Dictionary<string, string> DescriptorPagedFields = new(
        StringComparer.Ordinal
    )
    {
        ["MachineInstanceDetail.transitions"] =
            $"{nameof(MachineInstanceQueriesOverHttpTests)}.{nameof(MachineInstanceQueriesOverHttpTests.Transitions_first_above_the_cap_reaches_the_service_as_the_cap)}",
    };

    private static readonly HashSet<string> PageArguments = new(StringComparer.Ordinal)
    {
        "skip",
        "take",
        "first",
        "last",
    };

    /// <summary>Public methods with a page argument that are not GraphQL operations reads, each with its reason.</summary>
    private static readonly HashSet<string> NotOperationsPages = new(StringComparer.Ordinal)
    {
        // The bounds themselves.
        $"{nameof(OperationsPageBounds)}.{nameof(OperationsPageBounds.Skip)}",
        $"{nameof(OperationsPageBounds)}.{nameof(OperationsPageBounds.Take)}",
    };

    // Trax.Api.GraphQL's resolvers, and the DTOs in Trax.Api whose methods HotChocolate serves as fields.
    private static IEnumerable<(string Name, bool Skip)> PagedResolvers() =>
        new[] { typeof(OperationsQueries).Assembly, typeof(BulkOperation).Assembly }
            .SelectMany(a => a.GetExportedTypes())
            .SelectMany(t =>
                t.GetMethods(
                        System.Reflection.BindingFlags.Public
                            | System.Reflection.BindingFlags.Instance
                            | System.Reflection.BindingFlags.Static
                            | System.Reflection.BindingFlags.DeclaredOnly
                    )
                    .Select(m =>
                        (
                            Name: $"{t.Name}.{m.Name}",
                            Arguments: m.GetParameters()
                                .Where(p =>
                                    p.Name is { } n
                                    && PageArguments.Contains(n)
                                    && (
                                        p.ParameterType == typeof(int)
                                        || p.ParameterType == typeof(int?)
                                    )
                                )
                                .Select(p => p.Name)
                                .ToList()
                        )
                    )
                    .Where(m => m.Arguments.Count > 0)
                    .Select(m => (m.Name, Skip: m.Arguments.Contains("skip")))
            )
            .Where(r => !NotOperationsPages.Contains(r.Name));

    // The field HotChocolate names a resolver method: without a Get prefix, camel-cased.
    private static string FieldName(string method)
    {
        var name =
            method.StartsWith("Get", StringComparison.Ordinal) && method.Length > 3
                ? method[3..]
                : method;
        return char.ToLowerInvariant(name[0]) + name[1..];
    }

    private static IEnumerable<string> PagedSchemaFields(HotChocolate.ISchemaDefinition schema)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var paged = new SortedSet<string>(StringComparer.Ordinal);
        var pending = new Stack<HotChocolate.Types.IObjectTypeDefinition>();
        foreach (var root in new[] { schema.QueryType, schema.MutationType })
            if (root is not null && root.Fields.TryGetField("operations", out var operations))
                pending.Push((HotChocolate.Types.IObjectTypeDefinition)operations.Type.NamedType());
        while (pending.TryPop(out var type))
        {
            if (!seen.Add(type.Name))
                continue;
            foreach (var field in type.Fields)
            {
                if (field.Name.StartsWith("__", StringComparison.Ordinal))
                    continue;
                if (
                    field.Arguments.Any(a =>
                        PageArguments.Contains(a.Name)
                        && string.Equals(a.Type.NamedType().Name, "Int", StringComparison.Ordinal)
                    )
                )
                    paged.Add($"{type.Name}.{field.Name}");
                if (field.Type.NamedType() is HotChocolate.Types.IObjectTypeDefinition inner)
                    pending.Push(inner);
            }
        }
        return paged;
    }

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

    /// <summary>
    /// Every paged read that takes a page size and no <c>skip</c> (keyset reads), each named by its resolver,
    /// answering how many rows it served or, for one that reads through the operations service, the size it passed.
    /// </summary>
    private static IEnumerable<(string Resolver, TestCaseData Case)> TakeOnlyCases()
    {
        yield return TakeOnly(
            "executionChildren",
            $"{nameof(OperationsQueries)}.{nameof(OperationsQueries.GetExecutionChildren)}",
            async (f, parent, take) =>
            {
                var page = await new OperationsQueries()
                    .GetExecutionChildren(parent, f, default, take: take)
                    .ConfigureAwait(false);
                page.Take.Should().Be(page.Items.Count);
                return page.Items.Count;
            }
        );
        yield return TakeOnly(
            "junctionRuns",
            $"{nameof(OperationsQueries)}.{nameof(OperationsQueries.GetJunctionRuns)}",
            async (f, parent, take) =>
                (
                    await new OperationsQueries()
                        .GetJunctionRuns(parent, f, default, take: take)
                        .ConfigureAwait(false)
                ).Count
        );
        yield return TakeOnly(
            "decisions",
            $"{nameof(OperationsQueries)}.{nameof(OperationsQueries.GetDecisions)}",
            (_, parent, take) => DecisionsTakePassed(parent, take)
        );
        yield return TakeOnly(
            "bulkOperation.failures",
            $"{nameof(BulkOperation)}.{nameof(BulkOperation.GetFailures)}",
            (_, _, take) => Task.FromResult(BulkFailuresServed(take))
        );
    }

    // The page size decisions passes to the operations service when asked for take.
    private static async Task<int> DecisionsTakePassed(long parent, int take)
    {
        var operations = Substitute.For<IOperationsService>();
        var passed = 0;
        operations
            .GetRecordedDecisionsAsync(
                parent,
                afterId: null,
                Arg.Do<int>(t => passed = t),
                Arg.Any<CancellationToken>()
            )
            .Returns(new RecordedDecisionPage(Items: [], Take: 0, NextCursor: null));
        await new OperationsQueries()
            .GetDecisions(parent, operations, default, take: take)
            .ConfigureAwait(false);
        return passed;
    }

    // A bulk operation with one failure more than the cap, read a page of take.
    private static int BulkFailuresServed(int take)
    {
        var run = new Trax.Api.Services.BulkOperations.BulkOperationRun(
            id: Guid.Empty,
            new Trax.Api.Services.BulkOperations.BulkOperationRequest(
                BulkOperationKind.Cancel,
                new BulkOperationFilter(),
                ExpectedCount: Rows,
                AskAfresh: false,
                Note: null
            ),
            new Trax.Api.Services.BulkOperations.BulkOperationActor(
                "operator",
                PrincipalId: null,
                PrincipalType: null
            ),
            startedAt: DateTime.UnixEpoch,
            new Trax.Api.Services.BulkOperations.BulkOperationSnapshot(Ids: [], BatchEnds: [])
        );
        run.Record(
            Rows,
            Enumerable.Range(1, Rows).Select(i => new BulkOperationFailure(i, "refused")).ToList(),
            took: TimeSpan.Zero
        );
        return run.Read().GetFailures(take).Count;
    }

    private static IEnumerable<TestCaseData> TakeOnlyQueries() =>
        TakeOnlyCases().Select(c => c.Case);

    private static (string Resolver, TestCaseData Case) TakeOnly(
        string name,
        string resolver,
        Func<IDataContextProviderFactory, long, int, Task<int>> query
    ) => (resolver, new TestCaseData(query).SetArgDisplayNames(name));

    [TestCaseSource(nameof(TakeOnlyQueries))]
    public async Task TakeOnly_TakeAboveTheCap_ReturnsAtMostTheCap(
        Func<IDataContextProviderFactory, long, int, Task<int>> query
    )
    {
        (await query(_factory.NotNull(), _parentId, 100_000))
            .Should()
            .Be(OperationsPageBounds.MaxPageSize, Because("caps an operations page at 500 rows"));
    }

    [TestCaseSource(nameof(TakeOnlyQueries))]
    public async Task TakeOnly_TakeZero_ReturnsOneRow(
        Func<IDataContextProviderFactory, long, int, Task<int>> query
    )
    {
        (await query(_factory.NotNull(), _parentId, 0))
            .Should()
            .Be(1, Because("clamps take to 1..500"));
    }

    private static class PagedFakeTrain;
}
