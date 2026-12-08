using Trax.Core.Extensions;

namespace Trax.StateMachine.Tests.Meta.Tests;

/// <summary>
/// Enforces the Trax dependency chain (AGENTS.md): a folder may reference a <c>Trax.*</c> package or project
/// only in its own family or an allowed upstream family, never a downstream or parallel one. The map below
/// is the whole chain; the test self-detects which folder it runs in from the <c>.slnx</c> at the folder's
/// .NET root and applies that folder's rule, so the identical file lives in every folder's Meta project.
///
/// <para>A <c>ProjectReference</c> is checked too, by the referenced project's file name, which is the
/// package id the project packs as.</para>
///
/// <para>This catches an upstream folder pulling in a downstream one, for example a test that references
/// Trax.Api.GraphQL from inside Trax.Effect, an Effect project that references a state-machine project, or a
/// state-machine project that references the mediator.</para>
///
/// <para>Enforces <c>Trax.Docs/adr/0003-a-repo-depends-only-on-what-is-upstream.md</c>.</para>
/// </summary>
[Property("adr", "Trax.Docs/adr/0003-a-repo-depends-only-on-what-is-upstream.md")]
[TestFixture]
public class DependencyDirectionTests
{
    // For each family, the full set of upstream families it may reference. Its own family is always
    // allowed. Core is the root; Effect -> Core; StateMachine -> Effect; Mediator -> StateMachine;
    // Scheduler -> Mediator; Api -> Scheduler; Cli -> Scheduler; Samples sits at the bottom and may
    // reference everything upstream. Docs sits below every package folder: its tests check the docs
    // against all of them.
    private static readonly IReadOnlyDictionary<string, string[]> AllowedUpstream = new Dictionary<
        string,
        string[]
    >(StringComparer.Ordinal)
    {
        ["Trax.Core"] = Array.Empty<string>(),
        ["Trax.Effect"] = new[] { "Trax.Core" },
        ["Trax.StateMachine"] = new[] { "Trax.Core", "Trax.Effect" },
        ["Trax.Mediator"] = new[] { "Trax.Core", "Trax.Effect", "Trax.StateMachine" },
        ["Trax.Scheduler"] = new[]
        {
            "Trax.Core",
            "Trax.Effect",
            "Trax.StateMachine",
            "Trax.Mediator",
        },
        ["Trax.Api"] = new[]
        {
            "Trax.Core",
            "Trax.Effect",
            "Trax.StateMachine",
            "Trax.Mediator",
            "Trax.Scheduler",
        },
        ["Trax.Cli"] = new[]
        {
            "Trax.Core",
            "Trax.Effect",
            "Trax.StateMachine",
            "Trax.Mediator",
            "Trax.Scheduler",
        },
        ["Trax.Samples"] = new[]
        {
            "Trax.Core",
            "Trax.Effect",
            "Trax.StateMachine",
            "Trax.Mediator",
            "Trax.Scheduler",
            "Trax.Api",
            "Trax.Cli",
        },
        ["Trax.Docs"] = new[]
        {
            "Trax.Core",
            "Trax.Effect",
            "Trax.StateMachine",
            "Trax.Mediator",
            "Trax.Scheduler",
            "Trax.Api",
            "Trax.Cli",
            "Trax.Samples",
        },
    };

    private static readonly string[] Families =
    {
        "Trax.Core",
        "Trax.Effect",
        "Trax.StateMachine",
        "Trax.Mediator",
        "Trax.Scheduler",
        "Trax.Api",
        "Trax.Cli",
        "Trax.Samples",
        "Trax.Docs",
        "Trax.Analyzers",
    };

    // Packages whose id carries no family prefix, and the family whose folder ships them.
    private static readonly IReadOnlyDictionary<string, string> Unprefixed = new Dictionary<
        string,
        string
    >(StringComparer.Ordinal)
    {
        ["Trax.Client"] = "Trax.StateMachine",
        ["Trax.Runner.Lambda"] = "Trax.Scheduler",
        ["Trax.Adr.Guard"] = "Trax.Docs",
        ["Trax.Skills.Publish"] = "Trax.Docs",
    };

    [Test]
    public void No_project_references_a_downstream_or_parallel_Trax_package()
    {
        var repo = DetectRepo();
        repo.Should()
            .NotBeNull("the current folder family should be detectable from the .slnx at its root");

        var projects = new List<(string Path, XDocument Project)>();
        foreach (var csproj in SourceFiles.Projects())
        {
            try
            {
                projects.Add((RepoRoot.Relative(csproj), XDocument.Load(csproj)));
            }
            catch (Exception ex)
            {
                Assert.Fail($"Failed to parse {RepoRoot.Relative(csproj)}: {ex.Message}");
                return;
            }
        }

        Offenders(repo.NotNull(), projects)
            .Should()
            .BeEmpty(
                $"{repo} may reference only its own family and its allowed upstream "
                    + $"[{string.Join(", ", AllowedUpstream[repo.NotNull()])}] per the Trax dependency chain. A "
                    + "package or project reference to any other Trax family points the wrong way "
                    + "(downstream or parallel), and one to a Trax id with no family must be mapped "
                    + "to the folder that ships it, in Families or Unprefixed. Offenders:\n  "
                    + string.Join("\n  ", Offenders(repo.NotNull(), projects))
            );
    }

    [TestCase("Trax.StateMachine", "Trax.Mediator")]
    [TestCase("Trax.StateMachine", "Trax.Mediator.Testing")]
    [TestCase("Trax.Effect", "Trax.StateMachine")]
    [TestCase("Trax.Effect", "Trax.StateMachine.Persistence")]
    [TestCase("Trax.Effect", "Trax.Client")]
    public void A_reference_against_the_chain_is_refused(string folder, string referenced)
    {
        Offenders(folder, [("x.csproj", ProjectReferencing(referenced))])
            .Should()
            .ContainSingle(
                $"{folder} is upstream of {referenced}'s family, so referencing it points the wrong way"
            );
    }

    [TestCase("Trax.Core", "Trax.Unmapped")]
    [TestCase("Trax.Samples", "Trax.Unmapped.Testing")]
    public void A_reference_to_a_Trax_id_with_no_family_is_refused(string folder, string referenced)
    {
        Offenders(folder, [("x.csproj", ProjectReferencing(referenced))])
            .Should()
            .ContainSingle(
                $"{referenced} is in no family, so the chain cannot say whether {folder} may reach it"
            );
    }

    [TestCase("Trax.StateMachine", "Trax.Effect.Data")]
    [TestCase("Trax.Mediator", "Trax.StateMachine.Persistence")]
    public void A_reference_along_the_chain_is_allowed(string folder, string referenced)
    {
        Offenders(folder, [("x.csproj", ProjectReferencing(referenced))])
            .Should()
            .BeEmpty($"{referenced} is in a family upstream of {folder}");
    }

    // Every reference in the given projects to a Trax family the folder may not reach, or to a Trax id
    // in no family, as "project -> reference [family]".
    private static List<string> Offenders(
        string repo,
        IEnumerable<(string Path, XDocument Project)> projects
    )
    {
        // Trax.Analyzers is analysis, not a dependency: every folder builds under it
        // (Trax.Docs/adr/0061), so any folder may reference it.
        var allowed = new HashSet<string>(AllowedUpstream[repo], StringComparer.Ordinal)
        {
            repo,
            "Trax.Analyzers",
        };
        var offenders = new List<string>();
        foreach (var (path, project) in projects)
        {
            foreach (var reference in project.Descendants())
            {
                var include = ReferencedName(reference);
                if (include is null || !include.StartsWith("Trax.", StringComparison.Ordinal))
                    continue;

                // A Trax id outside every family is refused rather than skipped: the chain cannot
                // say whether the folder may reach it until it is mapped to the folder that ships it.
                var family = FamilyOf(include);
                if (family is null)
                    offenders.Add(
                        $"{path} -> {include} [no family: map it in Families or Unprefixed]"
                    );
                else if (!allowed.Contains(family))
                    offenders.Add($"{path} -> {include} [{family}]");
            }
        }
        return offenders;
    }

    private static XDocument ProjectReferencing(string referenced) =>
        XDocument.Parse(
            $"""<Project><ItemGroup><ProjectReference Include="../{referenced}/{referenced}.csproj" /></ItemGroup></Project>"""
        );

    // The package id of a PackageReference, or the project name of a ProjectReference (its file name without
    // the extension, which is the package id the project packs as). Any other element yields null.
    private static string? ReferencedName(XElement reference)
    {
        var include = reference.Attribute("Include")?.Value;
        if (string.IsNullOrEmpty(include))
            return null;
        return reference.Name.LocalName switch
        {
            "PackageReference" => include,
            "ProjectReference" => Path.GetFileNameWithoutExtension(include.Replace('\\', '/')),
            _ => null,
        };
    }

    private static string? FamilyOf(string package) =>
        Unprefixed.TryGetValue(package, out var family)
            ? family
            : Families.FirstOrDefault(f =>
                package.Equals(f, StringComparison.Ordinal)
                || package.StartsWith(f + ".", StringComparison.Ordinal)
            );

    private static string? DetectRepo()
    {
        var slnx = Directory
            .EnumerateFiles(RepoRoot.Path, "*.slnx", SearchOption.TopDirectoryOnly)
            .FirstOrDefault();
        if (slnx is null)
            return null;
        var name = Path.GetFileNameWithoutExtension(slnx);
        return AllowedUpstream.ContainsKey(name) ? name : null;
    }
}
