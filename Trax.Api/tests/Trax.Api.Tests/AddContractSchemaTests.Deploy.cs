using AwesomeAssertions;
using Trax.Api.Tests.AuthE2E;
using Trax.Effect.Configuration.Deploy;
using Trax.Effect.Data.Extensions;

namespace Trax.Api.Tests;

/// <summary>
/// A host's deploy export names each contract schema it serves and the path it is served at, so
/// <c>trax deploy</c> routes to a host that serves only contracts as it does to one that serves
/// the trax schema.
/// </summary>
public partial class AddContractSchemaTests
{
    [Test]
    public async Task A_host_that_serves_only_a_contract_exports_its_path_and_the_api_role()
    {
        var manifest = await ExportAsync(trains: InTheContract);

        // Format version 2 added the contracts: a trax that reads up to 1 refuses the manifest, saying to update it.
        manifest.Version.Should().Be(2);
        manifest.Roles.Should().Equal("api");
        manifest.Endpoints.GraphQL.Should().BeNull();
        manifest
            .Endpoints.Contracts.Should()
            .BeEquivalentTo(
                new Dictionary<string, string>(StringComparer.Ordinal) { ["tracker"] = Path }
            );
    }

    [Test]
    public async Task A_host_with_a_trax_query_and_a_contract_exports_both_paths()
    {
        var manifest = await ExportAsync(trains: r =>
            InTheContract(r) || r.ServiceType == typeof(IEchoTrain)
        );

        manifest.Roles.Should().Equal("api");
        manifest.Endpoints.GraphQL.Should().Be("/trax/graphql");
        manifest
            .Endpoints.Contracts.Should()
            .BeEquivalentTo(
                new Dictionary<string, string>(StringComparer.Ordinal) { ["tracker"] = Path }
            );
    }

    private static async Task<DeployManifest> ExportAsync(
        Func<Trax.Mediator.Services.TrainDiscovery.TrainRegistration, bool> trains
    )
    {
        var directory = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            $"trax-contract-deploy-{Guid.NewGuid():N}"
        );
        var file = System.IO.Path.Combine(directory, "deploy.json");
        try
        {
            var app = Build(Full, trains);
            await using (app.ConfigureAwait(false))
                await app.RunTraxAsync(
                        ["--trax-export-deploy", file],
                        cancellationToken: CancellationToken.None
                    )
                    .ConfigureAwait(false);
            return DeployManifest.Read(
                await File.ReadAllTextAsync(file, CancellationToken.None).ConfigureAwait(false)
            );
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }
}
