using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using AwesomeAssertions;
using Trax.Core.Extensions;
using Trax.Effect.Configuration.Deploy;

namespace Trax.Cli.Tests.UnitTests;

/// <summary>
/// The deploy manifest a host reports is read by the trax tool built with it. Format version 2 added the contract
/// schemas a host serves, so a trax that knows only version 1, and would route to none of them, refuses such a
/// manifest and says to update the tool; this one reads it. A change to the manifest's shape is a new format version:
/// the shape of each version is recorded here, and the current one must match what the types serialize today.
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

    /// <summary>
    /// The JSON shape of each format version, one line a leaf, sorted. Add a version's shape when you bump
    /// <see cref="DeployManifest.CurrentVersion"/>, and leave the older ones as they were.
    /// </summary>
    private static readonly Dictionary<int, string> Shapes = new()
    {
        [2] = """
            authentication[].handler: String
            authentication[].name: String
            database.migratesOnStart: Boolean
            database.provider: String
            endpoints.console: String
            endpoints.contracts{}: String
            endpoints.graphQL: String
            endpoints.health: String
            roles[]: String
            secretSources[]: String
            transports[]: String
            version: Int32
            """,
    };

    [Test]
    public void Shape_changes_bump_the_version()
    {
        var shape = Shape();

        Shapes
            .Should()
            .ContainKey(
                DeployManifest.CurrentVersion,
                "every format version records its shape here; add this one's:\n" + shape
            );
        shape
            .Should()
            .Be(
                Shapes[DeployManifest.CurrentVersion].ReplaceLineEndings("\n"),
                $"the manifest's shape changed and CurrentVersion is still {DeployManifest.CurrentVersion}. A trax "
                    + "that reads this version would read the new manifest without what it adds: bump "
                    + "CurrentVersion, and record the new shape under the new version"
            );
    }

    /// <summary>Every leaf of the manifest as the serializer names it, with its type, sorted.</summary>
    private static string Shape()
    {
        var options = new JsonSerializerOptions
        {
            // As DeployManifest reads and writes it.
            RespectNullableAnnotations = false,
            RespectRequiredConstructorParameters = false,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        };
        var lines = new List<string>();
        Walk(options, typeof(DeployManifest), "", lines);
        return string.Join('\n', lines.Order(StringComparer.Ordinal));
    }

    private static void Walk(
        JsonSerializerOptions options,
        Type type,
        string path,
        List<string> lines
    )
    {
        var info = options.GetTypeInfo(type);
        switch (info.Kind)
        {
            case JsonTypeInfoKind.Object:
                foreach (var property in info.Properties)
                    Walk(
                        options,
                        property.PropertyType,
                        path.Length == 0 ? property.Name : $"{path}.{property.Name}",
                        lines
                    );
                break;
            case JsonTypeInfoKind.Enumerable:
                Walk(options, info.ElementType.NotNull(), path + "[]", lines);
                break;
            case JsonTypeInfoKind.Dictionary:
                Walk(options, info.ElementType.NotNull(), path + "{}", lines);
                break;
            default:
                lines.Add($"{path}: {(Nullable.GetUnderlyingType(type) ?? type).Name}");
                break;
        }
    }
}
