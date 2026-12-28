using System.Globalization;
using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using HotChocolate;
using HotChocolate.Execution;
using HotChocolate.Types;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Trax.Api.GraphQL.Configuration.TraxGraphQLBuilder;
using Trax.Api.GraphQL.Extensions;
using Trax.Api.Services.HealthCheck;
using Trax.Core.Extensions;
using Trax.Effect.Attributes;
using Trax.Effect.Configuration.TraxBuilder;
using Trax.Effect.Services.EffectRegistry;
using Trax.Mediator.Services.TrainDiscovery;
using Trax.Scheduler.Services.TraxScheduler;

namespace Trax.Api.Tests.Paging;

/// <summary>
/// The paging styles a query model can take (cursor, offset, none, and the schema default the
/// host sets with <c>DefaultPaging</c>) and the bounds both paged styles hold a page to. Runs on
/// SQLite: the in-memory provider treats a negative <c>Skip</c> as zero, which hides what a real
/// provider does with one. The bounds are ADR 0046 (<see cref="Adr"/>).
/// </summary>
[TestFixture]
[Property("adr", "docs/adr/0046-a-query-model-page-starts-at-most-maxoffsetskip-rows-in.md")]
public class QueryModelPagingTests
{
    private const string Adr =
        "docs/adr/0046-a-query-model-page-starts-at-most-maxoffsetskip-rows-in.md";

    private static readonly string[] Names = ["alder", "birch", "beech", "cedar", "bay"];

    private readonly List<SqliteConnection> _connections = [];
    private CommandCounter _commands = new();

    [TearDown]
    public void CloseConnections()
    {
        foreach (var connection in _connections)
            connection.Dispose();
        _connections.Clear();
    }

    #region Fixture

    // Sibling query-model fields resolve at once, each with its own context: a context built while
    // another's reader is open must not touch that reader's connection.
    [Test]
    public async Task A_context_built_while_another_reads_opens_its_own_connection()
    {
        await using var provider = await BuildProviderAsync();
        await using var reading = provider.CreateAsyncScope();
        await using var rows = reading
            .ServiceProvider.GetRequiredService<PagingDbContext>()
            .Ledgers.AsAsyncEnumerable()
            .GetAsyncEnumerator();
        (await rows.MoveNextAsync()).Should().BeTrue();

        await using var other = provider.CreateAsyncScope();
        var count = await other
            .ServiceProvider.GetRequiredService<PagingDbContext>()
            .Notebooks.CountAsync();

        count.Should().Be(Names.Length);
    }

    #endregion

    #region Offset

    [TestCase("", -1L)]
    [TestCase("not base64!", -1L)]
    [TestCase("MTI=", 12L)]
    public void A_cursor_reads_as_its_row_index_or_as_none(string cursor, long index) =>
        Trax.Api.GraphQL.TypeModules.QueryModelPageBounds.IndexOf(cursor).Should().Be(index);

    // Longer in UTF-8 than the decode buffer: read as no cursor rather than overflowing it.
    [Test]
    public void A_cursor_of_non_ascii_text_reads_as_none() =>
        Trax
            .Api.GraphQL.TypeModules.QueryModelPageBounds.IndexOf(new string('é', 64))
            .Should()
            .Be(-1);

    // A row the query reads is a node, so a page declares its items non-null and a client reads them without
    // filtering nulls.
    [Test]
    public async Task Offset_ItemsAreDeclaredNonNull()
    {
        var executor = await BuildExecutorAsync();
        var discover = (ObjectType)executor.Schema.Types["DiscoverQueries"];
        var page = (ObjectType)discover.Fields["ledgers"].Type.NamedType();

        page.Fields["items"].Type.Print().Should().EndWith("!]");
    }

    [Test]
    public async Task Offset_SkipAndTake_ReturnsTheSliceWithPageInfoAndTotalCount()
    {
        var executor = await BuildExecutorAsync();

        using var doc = await ExecuteAsync(
            executor,
            """
            { discover { ledgers(skip: 1, take: 2, order: [{ id: ASC }]) {
                items { id }
                pageInfo { hasNextPage hasPreviousPage }
                totalCount
            } } }
            """
        );

        var ledgers = Field(doc, "ledgers");
        Ids(ledgers.GetProperty("items")).Should().Equal(2, 3);
        ledgers.GetProperty("pageInfo").GetProperty("hasNextPage").GetBoolean().Should().BeTrue();
        ledgers
            .GetProperty("pageInfo")
            .GetProperty("hasPreviousPage")
            .GetBoolean()
            .Should()
            .BeTrue();
        ledgers.GetProperty("totalCount").GetInt32().Should().Be(5);
    }

    [Test]
    public async Task Offset_WhereAndOrder_MatchTheCursorField()
    {
        var executor = await BuildExecutorAsync();

        using var offset = await ExecuteAsync(
            executor,
            """
            { discover { ledgers(take: 50, where: { name: { startsWith: "b" } }, order: [{ name: DESC }]) {
                items { name }
                totalCount
            } } }
            """
        );
        using var cursor = await ExecuteAsync(
            executor,
            """
            { discover { journals(first: 50, where: { name: { startsWith: "b" } }, order: [{ name: DESC }]) {
                nodes { name }
                totalCount
            } } }
            """
        );

        var offsetNames = NamesOf(Field(offset, "ledgers").GetProperty("items"));
        offsetNames.Should().Equal("birch", "beech", "bay");
        offsetNames.Should().Equal(NamesOf(Field(cursor, "journals").GetProperty("nodes")));
        Field(offset, "ledgers").GetProperty("totalCount").GetInt32().Should().Be(3);
    }

    [Test]
    public async Task Offset_Projection_ReadsOnlyWhatIsSelectedOrRequired()
    {
        var executor = await BuildExecutorAsync();

        using var unrequired = await ExecuteAsync(
            executor,
            "{ discover { ledgers(take: 2, order: [{ id: ASC }]) { items { echoId echoName } } } }"
        );
        using var required = await ExecuteAsync(
            executor,
            "{ discover { ledgers(take: 2, order: [{ id: ASC }]) { items { echoNameRequired } } } }"
        );

        var plain = Field(unrequired, "ledgers").GetProperty("items").EnumerateArray().ToArray();
        plain.Select(i => i.GetProperty("echoId").GetInt32()).Should().Equal(1, 2);
        // Name was neither selected nor required, so projection left it out of the SELECT.
        plain
            .Select(i => i.GetProperty("echoName").GetString())
            .Should()
            .Equal("<unset>", "<unset>");
        Field(required, "ledgers")
            .GetProperty("items")
            .EnumerateArray()
            .Select(i => i.GetProperty("echoNameRequired").GetString())
            .Should()
            .Equal("alder", "birch");
    }

    [Test]
    public async Task Offset_SkipAtTheCap_IsAccepted()
    {
        var executor = await BuildExecutorAsync(g => g.MaxOffsetSkip(4));

        using var doc = await ExecuteAsync(
            executor,
            "{ discover { ledgers(skip: 4, take: 10, order: [{ id: ASC }]) { items { id } } } }"
        );

        Ids(Field(doc, "ledgers").GetProperty("items")).Should().Equal(5);
    }

    [Test]
    public async Task Offset_SkipAboveTheCap_IsRefusedBeforeAnyQuery()
    {
        var executor = await BuildExecutorAsync(g => g.MaxOffsetSkip(4));

        var error = await RefusedAsync(
            executor,
            "{ discover { ledgers(skip: 5, take: 10) { items { id } totalCount } } }"
        );

        error.Code.Should().Be("TRAX_SKIP_TOO_DEEP", "per " + Adr);
        error.Extensions.NotNull()["maxSkip"].Should().Be(4);
    }

    [Test]
    public async Task Offset_SkipFromAVariable_IsCapped()
    {
        var executor = await BuildExecutorAsync(g => g.MaxOffsetSkip(4));
        _commands.Reset();

        var result = (
            await executor.ExecuteAsync(
                OperationRequestBuilder
                    .New()
                    .SetDocument(
                        "query($s: Int) { discover { ledgers(skip: $s, take: 10) { items { id } } } }"
                    )
                    .SetVariableValues(
                        new Dictionary<string, object?>(StringComparer.Ordinal) { ["s"] = 5 }
                    )
                    .Build()
            )
        ).ExpectOperationResult();

        result
            .Errors.Should()
            .ContainSingle()
            .Which.Code.Should()
            .Be("TRAX_SKIP_TOO_DEEP", "per " + Adr);
        _commands.Count.Should().Be(0);
    }

    [Test]
    public async Task Offset_DefaultCap_RefusesALargeSkip()
    {
        var executor = await BuildExecutorAsync();

        var error = await RefusedAsync(
            executor,
            string.Create(
                CultureInfo.InvariantCulture,
                $"{{ discover {{ ledgers(skip: {TraxGraphQLBuilder.DefaultMaxOffsetSkip + 1}, take: 10) {{ totalCount }} }} }}"
            )
        );

        error.Code.Should().Be("TRAX_SKIP_TOO_DEEP", "per " + Adr);
    }

    [TestCase("skip: -1, take: 2")]
    [TestCase("skip: -3, take: -2")]
    [TestCase("take: -1")]
    [TestCase("take: -3")]
    public async Task Offset_NegativeSkipOrTake_IsRefusedBeforeAnyQuery(string arguments)
    {
        var executor = await BuildExecutorAsync();

        var error = await RefusedAsync(
            executor,
            $"{{ discover {{ ledgers({arguments}) {{ items {{ id }} totalCount }} }} }}"
        );

        error.Code.Should().Be("TRAX_INVALID_PAGE");
    }

    [Test]
    public async Task Offset_TakeZero_ReturnsTheCountAndNoRows()
    {
        var executor = await BuildExecutorAsync();

        using var doc = await ExecuteAsync(
            executor,
            "{ discover { ledgers(take: 0) { items { id } totalCount } } }"
        );

        Ids(Field(doc, "ledgers").GetProperty("items")).Should().BeEmpty();
        Field(doc, "ledgers").GetProperty("totalCount").GetInt32().Should().Be(5);
    }

    [Test]
    public async Task Offset_TakeAboveTheMaxPageSize_IsRefusedByHotChocolate()
    {
        var executor = await BuildExecutorAsync();

        var error = await RefusedAsync(
            executor,
            "{ discover { ledgers(take: 51) { items { id } } } }"
        );

        // HotChocolate's "maximum allowed items per page were exceeded".
        error.Code.Should().Be("HC0051");
    }

    #endregion

    #region Cursor bounds

    [Test]
    public async Task Cursor_AfterWithinTheCap_IsAccepted()
    {
        var executor = await BuildExecutorAsync(g => g.MaxOffsetSkip(2));
        var cursor = await EndCursorAsync(executor, first: 2); // row index 1

        using var doc = await ExecuteAsync(
            executor,
            $$"""{ discover { journals(first: 2, after: "{{cursor}}", order: [{ id: ASC }]) { nodes { id } } } }"""
        );

        Ids(Field(doc, "journals").GetProperty("nodes")).Should().Equal(3, 4);
    }

    [Test]
    public async Task Cursor_AfterPastTheCap_IsRefusedBeforeAnyQuery()
    {
        var executor = await BuildExecutorAsync(g => g.MaxOffsetSkip(2));
        var cursor = await EndCursorAsync(executor, first: 4); // row index 3

        var error = await RefusedAsync(
            executor,
            $$"""{ discover { journals(first: 1, after: "{{cursor}}", order: [{ id: ASC }]) { nodes { id } totalCount } } }"""
        );

        error.Code.Should().Be("TRAX_SKIP_TOO_DEEP", "per " + Adr);
        error.Extensions.NotNull()["maxSkip"].Should().Be(2);
    }

    [Test]
    public async Task Cursor_BeforePastTheCap_IsRefusedBeforeAnyQuery()
    {
        var executor = await BuildExecutorAsync(g => g.MaxOffsetSkip(2));
        var cursor = await EndCursorAsync(executor, first: 4);

        var error = await RefusedAsync(
            executor,
            $$"""{ discover { journals(last: 1, before: "{{cursor}}", order: [{ id: ASC }]) { nodes { id } } } }"""
        );

        error.Code.Should().Be("TRAX_SKIP_TOO_DEEP", "per " + Adr);
    }

    [Test]
    public async Task Cursor_LastWithBeforeWithinTheCap_IsAccepted()
    {
        var executor = await BuildExecutorAsync(g => g.MaxOffsetSkip(4));
        var cursor = await EndCursorAsync(executor, first: 4); // row index 3

        using var doc = await ExecuteAsync(
            executor,
            $$"""{ discover { journals(last: 2, before: "{{cursor}}", order: [{ id: ASC }]) { nodes { id } } } }"""
        );

        Ids(Field(doc, "journals").GetProperty("nodes")).Should().Equal(2, 3);
    }

    [Test]
    public async Task Cursor_LastWithoutBefore_IsRefusedBeforeAnyQuery()
    {
        var executor = await BuildExecutorAsync(g => g.MaxOffsetSkip(2));

        var error = await RefusedAsync(
            executor,
            "{ discover { journals(last: 1, order: [{ id: ASC }]) { nodes { id } totalCount } } }"
        );

        error.Code.Should().Be("TRAX_SKIP_TOO_DEEP", "per " + Adr);
        error.Extensions.NotNull()["maxSkip"].Should().Be(2);
    }

    [Test]
    public async Task Cursor_ForgedDeepCursor_IsRefusedBeforeAnyQuery()
    {
        var executor = await BuildExecutorAsync();
        var forged = Convert.ToBase64String(
            Encoding.UTF8.GetBytes(
                (TraxGraphQLBuilder.DefaultMaxOffsetSkip + 1).ToString(CultureInfo.InvariantCulture)
            )
        );

        var error = await RefusedAsync(
            executor,
            $$"""{ discover { journals(first: 1, after: "{{forged}}") { nodes { id } } } }"""
        );

        error.Code.Should().Be("TRAX_SKIP_TOO_DEEP", "per " + Adr);
    }

    #endregion

    #region Default style

    [Test]
    public async Task NoSetting_DefaultModelIsCursorPaged()
    {
        var executor = await BuildExecutorAsync();

        using var doc = await ExecuteAsync(
            executor,
            "{ discover { notebooks(first: 2, order: [{ id: ASC }]) { nodes { id } pageInfo { endCursor } } } }"
        );

        Ids(Field(doc, "notebooks").GetProperty("nodes")).Should().Equal(1, 2);
    }

    [Test]
    public async Task NoSetting_CursorFieldShapeIsUnchanged()
    {
        var executor = await BuildExecutorAsync();

        // Captured from origin/main before offset paging existed (the `widgets` model in
        // QueryModelProjectionTests, with its names swapped for this fixture's `notebooks`).
        Describe(executor, "notebooks", "Notebooks").Should().Be(ExpectedCursorShape);
    }

    [Test]
    public async Task DefaultPagingOffset_ChangesOnlyModelsThatLeaveItAtDefault()
    {
        var executor = await BuildExecutorAsync(g => g.DefaultPaging(TraxPaging.Offset));

        using var doc = await ExecuteAsync(
            executor,
            """
            { discover {
                notebooks(skip: 3, take: 10, order: [{ id: ASC }]) { items { id } totalCount }
                journals(first: 1, order: [{ id: ASC }]) { nodes { id } }
                pamphlets(order: [{ id: ASC }]) { id }
            } }
            """
        );

        Ids(Field(doc, "notebooks").GetProperty("items")).Should().Equal(4, 5);
        Ids(Field(doc, "journals").GetProperty("nodes")).Should().Equal(1);
        Ids(Field(doc, "pamphlets")).Should().Equal(1, 2, 3, 4, 5);
    }

    [Test]
    public async Task DefaultPagingNone_MakesDefaultModelsPlainLists()
    {
        var executor = await BuildExecutorAsync(g => g.DefaultPaging(TraxPaging.None));

        using var doc = await ExecuteAsync(
            executor,
            "{ discover { notebooks(order: [{ id: ASC }]) { id } } }"
        );

        Ids(Field(doc, "notebooks")).Should().Equal(1, 2, 3, 4, 5);
    }

    [Test]
    public void DefaultPaging_Default_Throws()
    {
        var builder = new TraxGraphQLBuilder(new ServiceCollection());

        var act = () => builder.DefaultPaging(TraxPaging.Default);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Test]
    public void Build_UndefinedPagingValue_Throws()
    {
        var builder = new TraxGraphQLBuilder(new ServiceCollection());
        builder.AddDbContext<UndefinedPagingDbContext>();

        var act = () => builder.Build();

        act.Should()
            .Throw<InvalidOperationException>()
            .WithMessage("*PagedScroll*Paging = 99*Default, None, Cursor or Offset*");
    }

    [Test]
    public void MaxOffsetSkip_Negative_Throws()
    {
        var builder = new TraxGraphQLBuilder(new ServiceCollection());

        var act = () => builder.MaxOffsetSkip(-1);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    #endregion

    #region Helpers

    private const string ExpectedCursorShape =
        "notebooks(first: Int, after: String, last: Int, before: String, where: PagedNotebookFilterInput, order: [PagedNotebookSortInput!]): NotebooksConnection"
        + "|"
        + "NotebooksConnection { pageInfo: PageInfo!, edges: [NotebooksEdge!], nodes: [PagedNotebook!], totalCount: Int! }"
        + "|"
        + "NotebooksEdge { cursor: String!, node: PagedNotebook! }"
        + "|"
        + "PageInfo { hasNextPage: Boolean!, hasPreviousPage: Boolean!, startCursor: String, endCursor: String }";

    private static string Describe(IRequestExecutor executor, string field, string typePrefix)
    {
        var schema = executor.Schema;
        var discover = (ObjectType)schema.Types["DiscoverQueries"];
        var f = discover.Fields[field];
        var lines = new List<string>
        {
            $"{f.Name}({string.Join(", ", f.Arguments.Select(a => $"{a.Name}: {a.Type.Print()}"))}): {f.Type.Print()}",
        };
        foreach (var name in new[] { $"{typePrefix}Connection", $"{typePrefix}Edge", "PageInfo" })
        {
            var t = (ObjectType)schema.Types[name];
            lines.Add(
                $"{name} {{ {string.Join(", ", t.Fields.Where(x => !x.IsIntrospectionField).Select(x => $"{x.Name}: {x.Type.Print()}"))} }}"
            );
        }
        return string.Join('|', lines);
    }

    private async Task<string> EndCursorAsync(IRequestExecutor executor, int first)
    {
        using var doc = await ExecuteAsync(
                executor,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{{ discover {{ journals(first: {first}, order: [{{ id: ASC }}]) {{ pageInfo {{ endCursor }} }} }} }}"
                )
            )
            .ConfigureAwait(false);
        return Field(doc, "journals")
            .GetProperty("pageInfo")
            .GetProperty("endCursor")
            .GetString()
            .NotNull();
    }

    private async Task<IError> RefusedAsync(IRequestExecutor executor, string query)
    {
        _commands.Reset();
        var result = (
            await executor.ExecuteAsync(query).ConfigureAwait(false)
        ).ExpectOperationResult();

        result.Errors.Should().ContainSingle();
        _commands.Count.Should().Be(0, "a refused page must not reach the database");
        return result.Errors[0];
    }

    private static async Task<JsonDocument> ExecuteAsync(IRequestExecutor executor, string query)
    {
        var result = (
            await executor.ExecuteAsync(query).ConfigureAwait(false)
        ).ExpectOperationResult();
        result.Errors.Should().BeNullOrEmpty();
        return JsonDocument.Parse(result.ToJson());
    }

    private static JsonElement Field(JsonDocument doc, string field) =>
        doc.RootElement.GetProperty("data").GetProperty("discover").GetProperty(field);

    private static int[] Ids(JsonElement list) =>
        [.. list.EnumerateArray().Select(e => e.GetProperty("id").GetInt32())];

    private static string?[] NamesOf(JsonElement list) =>
        [.. list.EnumerateArray().Select(e => e.GetProperty("name").GetString())];

    private async Task<IRequestExecutor> BuildExecutorAsync(
        Action<TraxGraphQLBuilder>? configure = null
    )
    {
        var provider = await BuildProviderAsync(configure).ConfigureAwait(false);
        return await provider
            .GetRequiredService<IRequestExecutorProvider>()
            .GetExecutorAsync("trax")
            .ConfigureAwait(false);
    }

    // One named in-memory database per fixture, shared by connection string: each context opens its
    // own connection to it. HotChocolate resolves sibling query-model fields concurrently, each with its
    // own context, and EF registers SQLite functions on a context's connection when it builds one; on a
    // single shared open connection that fails with SQLite error 5 while another context's reader is
    // open. The connection kept here only holds the database alive until TearDown.
    private async Task<ServiceProvider> BuildProviderAsync(
        Action<TraxGraphQLBuilder>? configure = null
    )
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = $"paging-{Guid.NewGuid():N}",
            Mode = SqliteOpenMode.Memory,
            Cache = SqliteCacheMode.Shared,
        }.ToString();
        var keepAlive = new SqliteConnection(connectionString);
        await keepAlive.OpenAsync().ConfigureAwait(false);
        _connections.Add(keepAlive);
        _commands = new CommandCounter();
        var commands = _commands;

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TraxMarker>();
        services.AddSingleton(Substitute.For<ITrainDiscoveryService>());
        services.AddSingleton(Substitute.For<IEffectRegistry>());
        services.AddSingleton(Substitute.For<ITraxScheduler>());
        services.AddSingleton(Substitute.For<ITraxHealthService>());
        services.AddDbContext<PagingDbContext>(o =>
            o.UseSqlite(connectionString).AddInterceptors(commands)
        );

        services.AddTraxGraphQL(g =>
        {
            g.AddDbContext<PagingDbContext>().AddTypeExtension<PagedLedgerProbe>();
            configure?.Invoke(g);
            return g;
        });

        var provider = services.BuildServiceProvider();

        var scope = provider.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            var db = scope.ServiceProvider.GetRequiredService<PagingDbContext>();
            await db.Database.EnsureCreatedAsync().ConfigureAwait(false);
            for (var i = 0; i < Names.Length; i++)
            {
                db.Ledgers.Add(new PagedLedger { Id = i + 1, Name = Names[i] });
                db.Journals.Add(new PagedJournal { Id = i + 1, Name = Names[i] });
                db.Notebooks.Add(new PagedNotebook { Id = i + 1, Name = Names[i] });
                db.Pamphlets.Add(new PagedPamphlet { Id = i + 1, Name = Names[i] });
            }
            await db.SaveChangesAsync().ConfigureAwait(false);
        }

        return provider;
    }

    #endregion
}
