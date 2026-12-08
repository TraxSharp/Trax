using AwesomeAssertions;

namespace Trax.Effect.Tests.Meta.Tests;

/// <summary>
/// Every project under <c>src</c> that references a client for infrastructure a deployment must
/// provide (RabbitMQ, SQS, Lambda, Postgres) records a <c>DeployFact</c>, so the manifest a host
/// exports with <c>--trax-export-deploy</c> names it. A package that connects to something and
/// records nothing exports a manifest that leaves it out, and the deployment starts and fails on
/// first use. A project that references such a client without connecting to it is listed with
/// the reason.
/// Guards Trax.Docs/adr/0060-a-trax-app-is-deployed-from-what-its-host-reports.md.
/// </summary>
[TestFixture]
[Property("adr", "Trax.Docs/adr/0060-a-trax-app-is-deployed-from-what-its-host-reports.md")]
public class InfrastructureRecordsADeployFactTests
{
    private const string Adr =
        "Trax.Docs/adr/0060-a-trax-app-is-deployed-from-what-its-host-reports.md";

    /// <summary>Projects that reference an infrastructure client and record nothing, and why.</summary>
    private static readonly Dictionary<string, string> Exempt = new(StringComparer.Ordinal)
    {
        ["Trax.Effect.Data"] =
            "the provider-neutral data layer: it opens no connection itself, and the provider "
            + "package a host adds (Trax.Effect.Data.Postgres) records the database",
        ["Trax.Effect.Data.Testing"] =
            "architecture-guard checkers run in a consumer's tests, never registered in a host",
    };

    [Test]
    public async Task Every_project_with_an_infrastructure_client_records_a_deploy_fact()
    {
        var clients = await DeployFactScan.ClientsAsync().ConfigureAwait(false);

        clients
            .Where(c => !c.Value && !Exempt.ContainsKey(c.Key))
            .Select(c => c.Key)
            .Should()
            .BeEmpty(
                "a registration that connects to infrastructure records it with DeployFact.Add, "
                    + "or the deploy export leaves it out and the deployment fails on first use. "
                    + $"See {Adr}"
            );
    }

    [Test]
    public async Task Every_exempt_project_still_references_a_client_and_records_nothing()
    {
        var clients = await DeployFactScan.ClientsAsync().ConfigureAwait(false);

        Exempt
            .Keys.Where(name => !clients.TryGetValue(name, out var records) || records)
            .Should()
            .BeEmpty($"a stale exemption would let a later project of that name pass. See {Adr}");
    }
}
