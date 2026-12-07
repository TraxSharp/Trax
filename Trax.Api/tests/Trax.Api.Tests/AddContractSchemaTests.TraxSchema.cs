using System.Net;
using System.Net.Http.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Trax.Api.GraphQL.PersistedOperations.Extensions;
using Trax.Api.Tests.AuthE2E;
using Trax.Api.Tests.Contracts;
using Trax.Effect.Data.Services.IDataContextFactory;
using Trax.Mediator.Services.TrainDiscovery;

namespace Trax.Api.Tests;

/// <summary>
/// A host whose <c>AddTraxGraphQL</c> has contracts and nothing for <c>/trax/graphql</c> builds no
/// trax schema and serves its contracts; a host with something for it serves both.
/// </summary>
public partial class AddContractSchemaTests
{
    [Test]
    public async Task A_host_that_serves_only_a_contract_starts_and_maps_no_trax_schema()
    {
        await using var host = await StartAsync(Full, trains: InTheContract);

        var body = await PostAsync(host, "{ server { name } }", apiKey: null);
        body.GetProperty("data")
            .GetProperty("server")
            .GetRawText()
            .Should()
            .Be("""{"name":"Widgets"}""");

        using var trax = await PostToAsync(host, "/trax/graphql", "{ __typename }");
        trax.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task A_host_with_a_trax_query_and_a_contract_serves_both()
    {
        await using var host = await StartAsync(
            Full,
            trains: r => InTheContract(r) || r.ServiceType == typeof(IEchoTrain)
        );

        var body = await PostAsync(host, "{ server { name } }", apiKey: null);
        body.GetProperty("data")
            .GetProperty("server")
            .GetRawText()
            .Should()
            .Be("""{"name":"Widgets"}""");

        using var trax = await PostToAsync(host, "/trax/graphql", "{ __typename }");
        trax.StatusCode.Should().Be(HttpStatusCode.OK);
        (await trax.Content.ReadAsStringAsync(CancellationToken.None).ConfigureAwait(false))
            .Should()
            .Be("""{"data":{"__typename":"RootQuery"}}""");
    }

    [Test]
    public async Task Client_documents_on_a_host_that_serves_only_contracts_refuse_the_start()
    {
        var act = () =>
            StartAsync(
                Full,
                trains: InTheContract,
                graphql: g =>
                    g.UsePersistedOperations(po =>
                        po.SingleNode().ClientDocuments("ops/tracker.graphql")
                    ),
                // The store reads through the Trax data context; the refusal comes before it is opened.
                more: s => s.AddSingleton(Substitute.For<IDataContextProviderFactory>())
            );

        (await act.Should().ThrowAsync<InvalidOperationException>()).WithMessage(
            "ClientDocuments(...) names documents for /trax/graphql, but this host serves no trax schema*"
        );
    }

    [Test]
    public async Task ConfigureSchema_on_a_host_that_serves_only_contracts_refuses_the_start()
    {
        var act = () =>
            StartAsync(
                Full,
                trains: InTheContract,
                graphql: g => g.ConfigureSchema(schema => schema.ModifyOptions(_ => { }))
            );

        (
            await act.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false)
        ).WithMessage("*found no GraphQL queries*");
    }

    private static bool InTheContract(TrainRegistration registration) =>
        string.Equals(
            registration.ServiceType.Namespace,
            typeof(ITrackerServerTrain).Namespace,
            StringComparison.Ordinal
        );

    /// <summary>
    /// The trains <c>AddTraxGraphQL</c> sees: those the mediator registered that
    /// <paramref name="trains"/> keeps, as though the host had registered only them.
    /// </summary>
    private static void OnlyTheseTrains(
        IServiceCollection services,
        Func<TrainRegistration, bool> trains
    )
    {
        var registered = new TrainDiscoveryService(services);
        var discovery = Substitute.For<ITrainDiscoveryService>();
        discovery.DiscoverTrains().Returns(_ => registered.DiscoverTrains().Where(trains).ToList());
        services.AddSingleton(discovery);
    }

    private static async Task<HttpResponseMessage> PostToAsync(
        WebApplication host,
        string path,
        string query
    )
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(new { query }),
        };
        return await host.GetTestClient()
            .SendAsync(request, CancellationToken.None)
            .ConfigureAwait(false);
    }
}
