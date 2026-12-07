using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Trax.Api.GraphQL.Configuration;
using Trax.Api.Tests.AuthE2E;
using Trax.Api.Tests.Contracts;

namespace Trax.Api.Tests;

/// <summary>
/// A contract's path is its own: one that is the trax schema's or the operations console's is
/// refused when the host maps it, not left for routing to find ambiguous on the first request.
/// </summary>
public partial class AddContractSchemaTests
{
    [TestCase("/trax/graphql")]
    [TestCase("/TRAX/GraphQL/")]
    public async Task A_contract_at_the_trax_schemas_path_refuses_the_host_and_names_it(string path)
    {
        var act = () =>
            StartAsync(
                contract => Mapped(contract.FromString(TrackerContract.Sdl)).At(path),
                trains: r => InTheContract(r) || r.ServiceType == typeof(IEchoTrain)
            );

        (
            await act.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false)
        ).WithMessage("*'tracker'*trax schema*At(*");
    }

    [Test]
    public async Task A_contract_at_the_consoles_path_refuses_the_host_and_names_it()
    {
        var act = () =>
            StartAsync(
                Full,
                beforeGraphQL: app =>
                    // As UseTraxApiDashboard leaves it when it maps the console first.
                    app.Services.GetRequiredService<GraphQLConfiguration>().MappedConsolePath =
                        "/Tracker/GraphQL"
            );

        (
            await act.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false)
        ).WithMessage("*'tracker'*console*At(*");
    }
}
