using AwesomeAssertions;
using HotChocolate;
using HotChocolate.Execution;
using HotChocolate.Language;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Trax.Api.GraphQL.Extensions;
using Trax.Api.GraphQL.PersistedOperations.Extensions;
using Trax.Api.GraphQL.PersistedOperations.Storage;
using Trax.Api.GraphQL.PersistedOperations.Storage.Exceptions;
using Trax.Api.Tests.Contracts;
using Trax.Api.Tests.PersistedOperations.Fixtures;
using Trax.Core.Extensions;
using Trax.Effect.Data.Postgres.Extensions;
using Trax.Effect.Data.Postgres.Utils;
using Trax.Effect.Extensions;
using Trax.Mediator.Extensions;
using Trax.Mediator.Services.TrainDiscovery;

namespace Trax.Api.Tests.PersistedOperations.IntegrationTests;

/// <summary>
/// A contract schema's persisted operations live in the one store under its prefix: a document
/// stored as <c>tracker:Q</c> is validated against the contract, served as <c>Q</c> on the
/// contract's endpoint and not on the trax schema's, and no longer served once deactivated.
/// </summary>
[TestFixture]
[Category("Integration")]
public class PersistedOperationContractSchemaTests
{
    private const string Document = "query Q { server { name } }";

    private ServiceProvider? _sp;
    private IPersistedOperationStore? _store;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        if (!PostgresFixture.IsPostgresReachable())
            Assert.Ignore("Postgres not reachable; skipping integration tests.");

        TrackerAnswers.Set<TrackerNothing, TrackerServer>(_ => new TrackerServer(
            "Widgets",
            1,
            ["items"]
        ));
        await DatabaseMigrator.Migrate(PostgresFixture.ConnectionString).ConfigureAwait(false);
        _sp = Build();
        _store = _sp.GetRequiredService<IPersistedOperationStore>();
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDown()
    {
        if (_sp is not null)
            await _sp.DisposeAsync().ConfigureAwait(false);
    }

    [SetUp]
    public Task SetUp() => PostgresFixture.ClearAsync();

    [Test]
    public async Task A_document_under_the_contracts_prefix_is_validated_against_the_contract()
    {
        await _store
            .NotNull()
            .UpsertAsync("tracker:Q", Document, options: null, CancellationToken.None)
            .ConfigureAwait(false);

        var act = () =>
            _store
                .NotNull()
                .UpsertAsync(
                    "tracker:Hello",
                    GraphQLFixture.ValidDocument,
                    options: null,
                    CancellationToken.None
                );

        await act.Should()
            .ThrowAsync<PersistedOperationValidationException>(
                "hello is a trax schema field, not the contract's"
            )
            .ConfigureAwait(false);
    }

    [Test]
    public async Task The_contracts_endpoint_serves_its_id_and_the_trax_schemas_does_not()
    {
        await _store
            .NotNull()
            .UpsertAsync("tracker:Q", Document, options: null, CancellationToken.None)
            .ConfigureAwait(false);

        (await ExecuteByIdAsync("tracker", "Q").ConfigureAwait(false))
            .Should()
            .Contain("Widgets", "the contract serves its own id");
        (await ExecuteByIdAsync("trax", "Q").ConfigureAwait(false))
            .Should()
            .NotContain("Widgets", "the trax schema reads its ids with no prefix");
    }

    [Test]
    public async Task A_deactivated_contract_document_is_no_longer_served_from_the_cache()
    {
        await _store
            .NotNull()
            .UpsertAsync("tracker:Q", Document, options: null, CancellationToken.None)
            .ConfigureAwait(false);
        (await ExecuteByIdAsync("tracker", "Q").ConfigureAwait(false)).Should().Contain("Widgets");

        await _store
            .NotNull()
            .DeactivateAsync("tracker:Q", tenantKey: null, "test", CancellationToken.None)
            .ConfigureAwait(false);

        (await ExecuteByIdAsync("tracker", "Q").ConfigureAwait(false))
            .Should()
            .NotContain("Widgets", "the contract's cached operation goes with the document");
    }

    private async Task<string> ExecuteByIdAsync(string schema, string id)
    {
        var executor = await _sp.NotNull()
            .GetRequiredService<IRequestExecutorProvider>()
            .GetExecutorAsync(schema, CancellationToken.None)
            .ConfigureAwait(false);
        var request = OperationRequestBuilder
            .New()
            .SetDocumentId(new OperationDocumentId(id))
            .Build();
        var result = await executor.ExecuteAsync(request).ConfigureAwait(false);
        return result.ExpectOperationResult().ToJson();
    }

    /// <summary>
    /// The persisted-operations stack over Postgres, with the trax schema's <c>hello</c> and the
    /// Tracker contract, whose trains the mediator runs.
    /// </summary>
    private static ServiceProvider Build()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTrax(trax =>
            trax.AddEffects(effects => effects.UsePostgres(PostgresFixture.ConnectionString))
                .AddMediator(mediator =>
                    mediator
                        .ScanAssemblies(typeof(PersistedOperationContractSchemaTests).Assembly)
                        .AllowMissingAuthorizationService()
                )
        );
        var registered = new TrainDiscoveryService(services);
        var discovery = Substitute.For<ITrainDiscoveryService>();
        discovery
            .DiscoverTrains()
            .Returns(_ =>
                registered
                    .DiscoverTrains()
                    .Where(r =>
                        string.Equals(
                            r.ServiceType.Namespace,
                            typeof(ITrackerServerTrain).Namespace,
                            StringComparison.Ordinal
                        )
                    )
                    .ToList()
            );
        services.AddSingleton(discovery);
        services.AddTraxGraphQL(g =>
            g.AddTypeExtension<GraphQLFixture.HelloQuery>()
                .UsePersistedOperations(po =>
                    po.SingleNode().GateManagement(roles: GraphQLFixture.ManagerRole)
                )
                .AddContractSchema(
                    "tracker",
                    c =>
                        c.FromString(TrackerContract.Sdl)
                            .At("/tracker/graphql")
                            .Field("Query.server", f => f.Train<ITrackerServerTrain>())
                            .Field("Query.item", f => f.Train<ITrackerItemTrain>())
                            .Field(
                                "Mutation.fileWork",
                                f =>
                                    f.Train<ITrackerFileWorkTrain>()
                                        .Idempotent("input.idempotencyKey")
                            )
                )
        );
        return services.BuildServiceProvider();
    }
}
