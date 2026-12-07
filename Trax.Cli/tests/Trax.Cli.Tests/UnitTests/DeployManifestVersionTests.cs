using System.Globalization;
using AwesomeAssertions;
using Trax.Effect.Configuration.Deploy;

namespace Trax.Cli.Tests.UnitTests;

/// <summary>
/// The deploy manifest a host reports is read by the trax tool built with it. Format version 2 added the contract
/// schemas a host serves, so a trax that knows only version 1, and would route to none of them, refuses such a
/// manifest and says to update the tool; this one reads it.
/// </summary>
public class DeployManifestVersionTests
{
    [Test]
    public void A_manifest_with_contract_schemas_is_format_version_2_and_is_read()
    {
        var manifest = DeployManifest.Read(
            """
            { "version": 2, "roles": ["api"],
              "endpoints": { "contracts": { "tracker": "/tracker/graphql" } } }
            """
        );

        DeployManifest.CurrentVersion.Should().Be(2);
        manifest.Endpoints.Contracts.Should().ContainKey("tracker");
    }

    [Test]
    public void A_manifest_from_a_newer_format_than_this_trax_reads_says_to_update_the_tool()
    {
        var newer = (DeployManifest.CurrentVersion + 1).ToString(CultureInfo.InvariantCulture);

        var act = () => DeployManifest.Read($$"""{ "version": {{newer}} }""");

        act.Should()
            .Throw<InvalidOperationException>()
            .WithMessage($"*format version {newer}*Update the trax tool*");
    }
}
