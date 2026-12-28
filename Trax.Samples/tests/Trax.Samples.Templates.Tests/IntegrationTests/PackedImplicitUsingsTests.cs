using System.IO.Compression;
using AwesomeAssertions;
using Trax.Samples.Templates.Tests.Utils;

namespace Trax.Samples.Templates.Tests.IntegrationTests;

/// <summary>
/// A Trax package packed from this commit carries the props that add its registration namespaces
/// as global usings: <c>build/</c> for a project that references it, <c>buildTransitive/</c> for
/// one that gets it through another package. The scaffolds <see cref="ScaffoldedTemplateTests"/>
/// builds restore these packages, so they compile with the usings; this checks the files are where
/// NuGet looks.
///
/// <para>Not ADR-enforcing: it checks the packing that
/// <c>/docs/reference/packages#namespaces-a-package-imports-for-you</c> describes.</para>
/// </summary>
[TestFixture]
public class PackedImplicitUsingsTests
{
    [TestCase("Trax.Effect")]
    [TestCase("Trax.Mediator")]
    [TestCase("Trax.Scheduler")]
    public async Task A_packed_package_carries_its_usings_for_direct_and_transitive_references(
        string id
    )
    {
        var packed = await ScaffoldFeed.Get();
        var nupkg = Path.Combine(packed.Feed, $"{id}.{packed.Version}.nupkg");
        File.Exists(nupkg).Should().BeTrue($"the scaffold feed packs {id}");

        var zip = await ZipFile.OpenReadAsync(nupkg).ConfigureAwait(false);
        await using (zip.ConfigureAwait(false))
        {
            zip.Entries.Select(e => e.FullName)
                .Should()
                .Contain($"build/{id}.props")
                .And.Contain($"buildTransitive/{id}.props");
        }
    }
}
