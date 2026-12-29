using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using HotChocolate.Language;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Trax.Api.Auth.ApiKey;
using Trax.Api.Extensions;
using Trax.Api.GraphQL.Configuration.TraxGraphQLBuilder;
using Trax.Api.GraphQL.Contracts;
using Trax.Api.GraphQL.Extensions;
using Trax.Api.Tests.Contracts;
using Trax.Effect.Data.InMemory.Extensions;
using Trax.Effect.Extensions;
using Trax.Effect.Provider.Json.Extensions;
using Trax.Mediator.Extensions;
using Trax.Mediator.Services.TrainDiscovery;

namespace Trax.Api.Tests;

/// <summary>
/// A Widgets host serves the Tracker contract, a schema Tracker wrote: the file as written, each
/// root field answered by its train, refused at startup when a field has no train or a train does
/// not fit its field, and an idempotent mutation run once per key.
/// </summary>
[TestFixture]
[NonParallelizable]
public partial class AddContractSchemaTests
{
    private const string Path = "/tracker/graphql";

    private const string Key = "kim-key";

    private const string AdminKey = "sam-admin-key";

    [OneTimeSetUp]
    public void Answers()
    {
        TrackerAnswers.Set<TrackerNothing, TrackerServer>(_ => new TrackerServer(
            "Widgets",
            1,
            ["items", "filing"]
        ));
        TrackerAnswers.Set<TrackerItemQuery, TrackerItem>(q => new TrackerItem(
            TrackerItemKind.PullRequest,
            $"{q.Owner}/{q.Repo}",
            [new TrackerNote("review", Url: null)]
        ));
        TrackerAnswers.Set<TrackerFileWork, TrackerFiled>(w => new TrackerFiled(
            "https://acme.example/" + w.Title,
            TrackerAnswers.RunsOf<TrackerFileWork>()
        ));
    }

    [Test]
    public async Task The_served_schema_is_the_file_as_written()
    {
        await using var host = await StartAsync(Full);

        using var response = await host.GetTestClient()
            .GetAsync(Path + "?sdl", CancellationToken.None)
            .ConfigureAwait(false);
        var served = await response
            .Content.ReadAsStringAsync(CancellationToken.None)
            .ConfigureAwait(false);

        Normalize(served).Should().Be(Normalize(TrackerContract.Sdl));
    }

    [Test]
    public async Task A_field_anyone_may_read_answers_without_a_key()
    {
        await using var host = await StartAsync(Full);

        var body = await PostAsync(host, "{ server { name version features } }", apiKey: null);

        body.GetProperty("data")
            .GetProperty("server")
            .GetRawText()
            .Should()
            .Be("""{"name":"Widgets","version":1,"features":["items","filing"]}""");
    }

    [Test]
    public async Task A_query_runs_its_train_with_the_arguments_and_reads_the_answer()
    {
        await using var host = await StartAsync(Full);

        var body = await PostAsync(
            host,
            """{ item(owner: "acme", repo: "widgets", number: 7) { kind title notes { label url } } }""",
            Key
        );

        body.GetProperty("data")
            .GetProperty("item")
            .GetRawText()
            .Should()
            .Be(
                """{"kind":"PULL_REQUEST","title":"acme/widgets","notes":[{"label":"review","url":null}]}"""
            );
    }

    [Test]
    public async Task A_caller_with_no_key_is_told_to_sign_in()
    {
        await using var host = await StartAsync(Full);

        var body = await PostAsync(
            host,
            """{ item(owner: "acme", repo: "widgets", number: 7) { title } }""",
            apiKey: null
        );

        body.GetProperty("errors")[0]
            .GetProperty("extensions")
            .GetProperty("code")
            .GetString()
            .Should()
            .Be("UNAUTHENTICATED");
    }

    [Test]
    public async Task A_repeated_idempotency_key_runs_the_train_once_and_answers_the_first_answer()
    {
        await using var host = await StartAsync(Full);
        var before = TrackerAnswers.RunsOf<TrackerFileWork>();
        const string mutation = """
            mutation { fileWork(input: { idempotencyKey: "k-1", title: "restock", kind: ISSUE }) { url runs } }
            """;

        var first = await PostAsync(host, mutation, Key);
        var second = await PostAsync(host, mutation, Key);

        TrackerAnswers.RunsOf<TrackerFileWork>().Should().Be(before + 1);
        second.GetProperty("data").GetRawText().Should().Be(first.GetProperty("data").GetRawText());
    }

    [Test]
    public async Task A_new_idempotency_key_past_the_callers_limit_is_refused_and_runs_nothing()
    {
        await using var host = await StartAsync(Full, graphql: g => g.MaxIdempotentAnswers(1, 10));
        const string first = """
            mutation { fileWork(input: { idempotencyKey: "limit-1", title: "restock", kind: ISSUE }) { url runs } }
            """;
        const string second = """
            mutation { fileWork(input: { idempotencyKey: "limit-2", title: "restock", kind: ISSUE }) { url runs } }
            """;

        var answered = await PostAsync(host, first, Key);
        var runs = TrackerAnswers.RunsOf<TrackerFileWork>();
        var refused = await PostAsync(host, second, Key);
        var repeated = await PostAsync(host, first, Key);

        TrackerAnswers.RunsOf<TrackerFileWork>().Should().Be(runs, "a refused key runs nothing");
        var error = refused.GetProperty("errors")[0].GetProperty("extensions");
        error.GetProperty("code").GetString().Should().Be("TRAX_IDEMPOTENCY_LIMIT");
        error.GetProperty("limit").GetInt32().Should().Be(1);
        repeated
            .GetProperty("data")
            .GetRawText()
            .Should()
            .Be(
                answered.GetProperty("data").GetRawText(),
                "a key already answered is answered again"
            );
    }

    [TestCase(0, 10)]
    [TestCase(1, 0)]
    [TestCase(11, 10)]
    public void Idempotency_limits_below_one_or_out_of_order_are_refused(int perCaller, int total)
    {
        var builder = new TraxGraphQLBuilder(new ServiceCollection());
        var act = () => builder.MaxIdempotentAnswers(perCaller, total);
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task A_root_field_with_no_train_refuses_the_host_and_names_it()
    {
        var act = () =>
            StartAsync(c =>
                c.FromString(TrackerContract.Sdl)
                    .At(Path)
                    .Field("Query.server", f => f.Train<ITrackerServerTrain>())
                    .Field("Query.item", f => f.Train<ITrackerItemTrain>())
            );

        (await act.Should().ThrowAsync<InvalidOperationException>()).WithMessage(
            "*Mutation.fileWork has no train*"
        );
    }

    [Test]
    public async Task A_train_missing_a_non_null_field_refuses_the_host_and_names_it()
    {
        var act = () =>
            StartAsync(c =>
                c.FromString(TrackerContract.Sdl)
                    .At(Path)
                    .Field("Query.server", f => f.Train<ITrackerServerTrain>())
                    .Field("Query.item", f => f.Train<ITrackerBrokenItemTrain>())
                    .Field(
                        "Mutation.fileWork",
                        f => f.Train<ITrackerFileWorkTrain>().Idempotent("input.idempotencyKey")
                    )
            );

        (await act.Should().ThrowAsync<InvalidOperationException>()).WithMessage(
            "*Item.kind has no member on*TrackerBrokenItem*"
        );
    }

    [Test]
    public async Task A_train_with_no_authorization_posture_refuses_the_host()
    {
        var act = () =>
            StartAsync(c =>
                c.FromString(TrackerContract.Sdl)
                    .At(Path)
                    .Field("Query.server", f => f.Train<ITrackerUnmarkedTrain>())
                    .Field("Query.item", f => f.Train<ITrackerItemTrain>())
                    .Field(
                        "Mutation.fileWork",
                        f => f.Train<ITrackerFileWorkTrain>().Idempotent("input.idempotencyKey")
                    )
            );

        (await act.Should().ThrowAsync<InvalidOperationException>()).WithMessage(
            "*Query.server*TrackerUnmarkedTrain*"
        );
    }

    [Test]
    public async Task A_description_its_owner_wrapped_over_lines_is_served_as_its_lines()
    {
        var wrapped = TrackerContract.Sdl.Replace(
            "\"Discovery. Needs no sign-in.\"",
            "\"Discovery.\n  Needs no sign-in.\"",
            StringComparison.Ordinal
        );
        await using var host = await StartAsync(contract => Mapped(contract.FromString(wrapped)));

        using var response = await host.GetTestClient()
            .GetAsync(Path + "?sdl", CancellationToken.None)
            .ConfigureAwait(false);
        var served = Utf8GraphQLParser.Parse(
            await response.Content.ReadAsStringAsync(CancellationToken.None).ConfigureAwait(false)
        );

        served
            .Definitions.OfType<ObjectTypeDefinitionNode>()
            .Single(t => string.Equals(t.Name.Value, "Query", StringComparison.Ordinal))
            .Fields.Single(f => string.Equals(f.Name.Value, "server", StringComparison.Ordinal))
            .Description?.Value.Should()
            .Be("Discovery.\nNeeds no sign-in.");
    }

    private static ContractSchemaBuilder Full(ContractSchemaBuilder contract) =>
        Mapped(contract.FromString(TrackerContract.Sdl));

    private static ContractSchemaBuilder Mapped(ContractSchemaBuilder contract) =>
        contract
            .At(Path)
            .Field("Query.server", f => f.Train<ITrackerServerTrain>())
            .Field("Query.item", f => f.Train<ITrackerItemTrain>())
            .Field(
                "Mutation.fileWork",
                f => f.Train<ITrackerFileWorkTrain>().Idempotent("input.idempotencyKey")
            );

    private static async Task<WebApplication> StartAsync(
        Func<ContractSchemaBuilder, ContractSchemaBuilder> contract,
        Func<TrainRegistration, bool>? trains = null,
        Func<TraxGraphQLBuilder, TraxGraphQLBuilder>? graphql = null,
        Action<IServiceCollection>? more = null,
        Action<WebApplication>? beforeGraphQL = null
    )
    {
        var app = Build(contract, trains, graphql, more, beforeGraphQL);
        try
        {
            await app.StartAsync(CancellationToken.None).ConfigureAwait(false);
            return app;
        }
        catch
        {
            await app.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// A Widgets host serving the Tracker contract, built but not started. <paramref name="trains"/>
    /// keeps the trains <c>AddTraxGraphQL</c> sees; <paramref name="graphql"/> adds to its builder;
    /// <paramref name="beforeGraphQL"/> runs on the app before <c>UseTraxGraphQL</c>.
    /// </summary>
    private static WebApplication Build(
        Func<ContractSchemaBuilder, ContractSchemaBuilder> contract,
        Func<TrainRegistration, bool>? trains = null,
        Func<TraxGraphQLBuilder, TraxGraphQLBuilder>? graphql = null,
        Action<IServiceCollection>? more = null,
        Action<WebApplication>? beforeGraphQL = null
    )
    {
        var builder = WebApplication.CreateBuilder(
            new WebApplicationOptions { EnvironmentName = Environments.Development }
        );
        builder.WebHost.UseTestServer();
        var services = builder.Services;
        services.AddLogging();
        services.AddRouting();
        services.AddTraxApiKeyAuth(keys => keys.Add(Key, id: "kim").Add(AdminKey, "sam", "Admin"));
        services.AddAuthorization(o => o.AddPolicy("AdminPolicy", p => p.RequireRole("Admin")));
        services.AddTrax(trax =>
            trax.AddEffects(effects => effects.UseInMemory().AddJson())
                .AddMediator(mediator =>
                    mediator
                        .ScanAssemblies(typeof(AddContractSchemaTests).Assembly)
                        .AllowMissingAuthorizationService()
                )
        );
        services.AddTraxApi();
        if (trains is not null)
            OnlyTheseTrains(services, trains);
        more?.Invoke(services);
        services.AddTraxGraphQL(g =>
        {
            var withContract = g.AddContractSchema("tracker", contract);
            return graphql is null ? withContract : graphql(withContract);
        });

        var app = builder.Build();
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        beforeGraphQL?.Invoke(app);
        app.UseTraxGraphQL();
        return app;
    }

    private static async Task<JsonElement> PostAsync(
        WebApplication host,
        string query,
        string? apiKey
    )
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Path)
        {
            Content = JsonContent.Create(new { query }),
        };
        if (apiKey is not null)
            request.Headers.Add("X-Api-Key", apiKey);
        using var response = await host.GetTestClient()
            .SendAsync(request, CancellationToken.None)
            .ConfigureAwait(false);
        var text = await response
            .Content.ReadAsStringAsync(CancellationToken.None)
            .ConfigureAwait(false);
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    /// <summary>
    /// The schema's definitions in a fixed order, without the cost analyzer's own <c>@cost</c>
    /// annotations: the server adds those to enforce its cost limit, and they change no type,
    /// field, argument, nullability or description.
    /// </summary>
    private static string Normalize(string sdl)
    {
        var document = Utf8GraphQLParser.Parse(sdl);
        return string.Join(
            '\n',
            document
                .Definitions.Where(d => d is not DirectiveDefinitionNode { Name.Value: "cost" })
                .Select(d => CostAnnotation.Replace(d.ToString(indented: false), string.Empty))
                .Order(StringComparer.Ordinal)
        );
    }

    [GeneratedRegex(
        @" @cost\(weight: ""[0-9.]+""\)",
        RegexOptions.None,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex CostAnnotation { get; }
}
