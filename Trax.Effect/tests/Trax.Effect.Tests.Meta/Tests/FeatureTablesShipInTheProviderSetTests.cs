namespace Trax.Effect.Tests.Meta.Tests;

/// <summary>
/// Only the two provider assemblies embed SQL. A feature package's table DDL goes into the
/// <c>Trax.Effect.Data.Postgres</c> and <c>Trax.Effect.Data.Sqlite</c> migration sets: scripts a
/// feature package embedded itself would ship and never run, because only the providers'
/// migrators read their own assembly's resources.
///
/// <para>The scan reads each shipped project's <c>EmbeddedResource</c> items as written; an item
/// built from another item (<c>@(...)</c>) is not resolved.</para>
///
/// <para>Enforces <c>Trax.Docs/adr/0009-feature-tables-ship-in-the-core-provider-set.md</c>.</para>
/// </summary>
[Property("adr", "Trax.Docs/adr/0009-feature-tables-ship-in-the-core-provider-set.md")]
[TestFixture]
public class FeatureTablesShipInTheProviderSetTests
{
    private static readonly HashSet<string> Providers = new(StringComparer.Ordinal)
    {
        "Trax.Effect.Data.Postgres",
        "Trax.Effect.Data.Sqlite",
    };

    [Test]
    public void OnlyTheProviderAssemblies_EmbedSql()
    {
        var projects = ShippedProjects(MonorepoRoot.Path).ToList();

        projects.Should().NotBeEmpty("the scan found no project under a src/ folder");
        Offenders(MonorepoRoot.Path, projects)
            .Should()
            .BeEmpty(
                "a feature package's tables ship in the core provider migration sets "
                    + "(Trax.Docs/adr/0009-feature-tables-ship-in-the-core-provider-set.md); a .sql "
                    + "file another assembly embeds is never run. Move the DDL into "
                    + "Trax.Effect.Data.Postgres and Trax.Effect.Data.Sqlite. Offenders:\n  "
                    + string.Join("\n  ", Offenders(MonorepoRoot.Path, projects))
            );
    }

    [Test]
    public async Task Guard_fails_on_a_feature_package_that_embeds_its_migrations()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "trax-effect-meta-sql",
            Guid.NewGuid().ToString("N")
        );
        var project = Path.Combine(
            root,
            "Trax.Thing",
            "src",
            "Trax.Thing.Feature",
            "Trax.Thing.Feature.csproj"
        );
        Directory.CreateDirectory(Path.GetDirectoryName(project) ?? root);
        await File.WriteAllTextAsync(
                project,
                "<Project><ItemGroup><EmbeddedResource Include=\"Migrations/*.sql\" /></ItemGroup></Project>"
            )
            .ConfigureAwait(false);
        try
        {
            Offenders(root, ShippedProjects(root).ToList())
                .Should()
                .ContainSingle(o =>
                    o.Contains("Trax.Thing.Feature.csproj", StringComparison.Ordinal)
                );
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    // Every csproj under a Trax.* folder's src/ (Trax.StateMachine/dotnet/src for the machines).
    private static IEnumerable<string> ShippedProjects(string root) =>
        Directory
            .GetDirectories(root, "Trax.*")
            .SelectMany(folder =>
                new[] { Path.Combine(folder, "src"), Path.Combine(folder, "dotnet", "src") }
            )
            .Where(Directory.Exists)
            .SelectMany(src => Directory.GetFiles(src, "*.csproj", SearchOption.AllDirectories))
            .Where(path =>
                !path.Split(Path.DirectorySeparatorChar)
                    .Any(part => part is "bin" or "obj" or "node_modules")
            );

    private static List<string> Offenders(string root, IEnumerable<string> projects) =>
        projects
            .Where(project => !Providers.Contains(Path.GetFileNameWithoutExtension(project)))
            .SelectMany(project =>
                XDocument
                    .Load(project)
                    .Descendants()
                    .Where(element =>
                        string.Equals(
                            element.Name.LocalName,
                            "EmbeddedResource",
                            StringComparison.Ordinal
                        )
                    )
                    .Select(element => (string?)element.Attribute("Include") ?? string.Empty)
                    .Where(include => include.Contains(".sql", StringComparison.OrdinalIgnoreCase))
                    .Select(include =>
                        $"{Path.GetRelativePath(root, project).Replace('\\', '/')}: {include}"
                    )
            )
            .ToList();
}
