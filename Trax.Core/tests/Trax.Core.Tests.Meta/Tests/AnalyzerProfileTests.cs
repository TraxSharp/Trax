using System.Globalization;

namespace Trax.Core.Tests.Meta.Tests;

/// <summary>
/// Every Trax folder builds under the Trax.Analyzers profile, and a rule is switched off in two
/// places only, each with its reason written beside it: for the whole repository in the root
/// <c>.globalconfig</c>, or a ban group for one folder in that folder's
/// <c>Directory.Build.props</c>.
///
/// <para>
/// Any other way of turning a rule off (a <c>#pragma</c>, a <c>[SuppressMessage]</c>, a
/// <c>NoWarn</c>, <c>RunAnalyzers</c>, a nearer configuration or ban file) works for one place
/// and leaves no reason behind, which is how a rule set stops being the same everywhere. This
/// scans the whole repository, not only Trax.Core.
/// </para>
///
/// <para>Enforces <c>Trax.Docs/adr/0061-analyzer-rules-are-a-vendors-default-set-every-one-an-error.md</c>.</para>
/// </summary>
[Property(
    "adr",
    "Trax.Docs/adr/0061-analyzer-rules-are-a-vendors-default-set-every-one-an-error.md"
)]
[TestFixture]
public partial class AnalyzerProfileTests
{
    private const string Adr =
        "Trax.Docs/adr/0061-analyzer-rules-are-a-vendors-default-set-every-one-an-error.md";

    // The .NET folders CI builds, each of which must build under the profile. Trax.Analyzers is
    // the profile: its rules are built before it exists, and its copied code keeps upstream's style.
    private static IEnumerable<string> Folders() =>
        CiFolders.Dotnet.Where(folder =>
            !string.Equals(folder, "Trax.Analyzers", StringComparison.Ordinal)
        );

    [TestCaseSource(nameof(Folders))]
    public void EveryFolder_BuildsUnderTheProfile(string folder)
    {
        var props = File.ReadAllText(MonorepoRoot.Combine(folder, "Directory.Build.props"));

        props
            .Should()
            .Contain(
                "Trax.Analyzers/Trax.Analyzers.InRepo.props",
                $"{folder} must import the profile from its Directory.Build.props. See {Adr}."
            );
    }

    [Test]
    public void RepositoryExemptions_EachCarryAReason_AndNameARule()
    {
        var rules = File.ReadAllLines(MonorepoRoot.Combine("Trax.Analyzers", "rules.txt"))
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .Select(line => line.Split(' ', 2)[0])
            .ToHashSet(StringComparer.Ordinal);

        var lines = File.ReadAllLines(MonorepoRoot.Combine(".globalconfig"));
        var problems = new List<string>();

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith('#') || line is "is_global = true")
                continue;

            var match = RuleSeverity.Match(line);
            if (!match.Success)
            {
                problems.Add(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"line {i + 1}: '{line}' is not a rule severity"
                    )
                );
                continue;
            }

            var rule = match.Groups["rule"].Value;
            if (!rules.Contains(rule))
                problems.Add(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"line {i + 1}: {rule} is not a rule in Trax.Analyzers/rules.txt"
                    )
                );

            if (!ReasonAbove(lines, i))
                problems.Add(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"line {i + 1}: {rule} has no '# Exempt:' or '# Deferred:' reason above it"
                    )
                );
        }

        problems
            .Should()
            .BeEmpty(
                "the root .globalconfig holds only the rules this repository turns off, each with "
                    + $"its reason on the line above. See {Adr}. Problems:\n  "
                    + string.Join("\n  ", problems)
            );
    }

    [Test]
    public async Task Sources_DoNotSuppressAProfileRule()
    {
        var offenders = new List<string>();

        foreach (var file in Files("*.cs").Where(file => !IsSelf(file)))
        {
            var text = await File.ReadAllTextAsync(file);
            // A generator's output (Reqnroll's feature code-behind) is not analysed, so its pragmas
            // switch off nothing of the profile. Only a header where generated code is allowed
            // counts; GeneratedCode_IsOnlyWhereAGeneratorWritesIt refuses one anywhere else.
            if (IsGenerated(file, text) && GeneratedCodeIsAllowed(file))
                continue;
            if (Suppression.IsMatch(text))
                offenders.Add(MonorepoRelative(file));
        }

        offenders
            .Should()
            .BeEmpty(
                "a rule of the profile is fixed where it fires, not switched off for one place: no "
                    + "#pragma warning disable (with or without ids) or [SuppressMessage] may name one. "
                    + $"See {Adr}. Offenders:\n  "
                    + string.Join("\n  ", offenders)
            );
    }

    [Test]
    public void BuildFiles_DoNotOptOut()
    {
        var offenders = new List<string>();

        foreach (var file in BuildFiles())
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                if (OptOut.IsMatch(lines[i]))
                    offenders.Add(
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"{MonorepoRelative(file)}:{i + 1}: {lines[i].Trim()}"
                        )
                    );
                else if (BanSwitch.IsMatch(lines[i]) && !CommentAbove(lines, i))
                    offenders.Add(
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"{MonorepoRelative(file)}:{i + 1}: a ban switched off with no reason above it"
                        )
                    );
            }
        }

        offenders
            .Should()
            .BeEmpty(
                "a project does not opt out of the profile: no NoWarn naming one of its rules, no "
                    + "RunAnalyzers=false, no TraxAnalyzers=false, no ImportDirectoryBuildProps=false, "
                    + "no GlobalAnalyzerConfigFiles or EditorConfigFiles item, no Analyzer or "
                    + "AdditionalFiles removed. A folder may switch a ban group "
                    + $"off (TraxBan*=false) with its reason in a comment above. See {Adr}. "
                    + "Offenders:\n  "
                    + string.Join("\n  ", offenders)
            );
    }

    [Test]
    public async Task NoNearerConfiguration_ChangesTheProfile()
    {
        var offenders = new List<string>();

        foreach (
            var file in Files(".editorconfig")
                .Concat(Files(".globalconfig"))
                .Where(file =>
                    !string.Equals(
                        file,
                        MonorepoRoot.Combine(".globalconfig"),
                        StringComparison.Ordinal
                    )
                )
        )
            if (NearerSetting.IsMatch(await File.ReadAllTextAsync(file)))
                offenders.Add(MonorepoRelative(file));

        offenders.AddRange(
            Files("BannedSymbols*.txt")
                .Concat(Files("BannedSyntaxes*.txt"))
                .Where(file => !IsUnder(file, "Trax.Analyzers"))
                .Select(MonorepoRelative)
        );

        offenders
            .Should()
            .BeEmpty(
                "the profile and its bans come from Trax.Analyzers and the root .globalconfig only; a "
                    + "nearer .editorconfig, .globalconfig or ban file changes them for one place. "
                    + $"See {Adr}. Offenders:\n  "
                    + string.Join("\n  ", offenders)
            );
    }

    [Test]
    public async Task GeneratedCode_IsOnlyWhereAGeneratorWritesIt()
    {
        var offenders = new List<string>();

        foreach (var file in Files("*.cs").Where(file => !IsSelf(file)))
            if (
                IsGenerated(file, await File.ReadAllTextAsync(file))
                && !GeneratedCodeIsAllowed(file)
            )
                offenders.Add(MonorepoRelative(file));

        offenders
            .Should()
            .BeEmpty(
                "the compiler runs no analyzer over a file named *.g.cs, *.designer.cs or "
                    + "*.generated.cs, or one whose header says <auto-generated>, so a hand-written "
                    + "file marked that way is outside the profile and outside "
                    + $"{nameof(Sources_DoNotSuppressAProfileRule)}. Generated code lives only where "
                    + $"{nameof(GeneratedCodePlaces)} says a generator writes it. See {Adr}. "
                    + "Offenders:\n  "
                    + string.Join("\n  ", offenders)
            );
    }

    [Test]
    public async Task EveryProject_ReachesTheProfile_ThroughItsDirectoryBuildProps()
    {
        var offenders = new List<string>();
        foreach (
            var project in Files("*.csproj")
                .Where(project => !ProfileExempt.Any(path => IsUnder(project, path)))
        )
            if (
                await ProfileProblemAsync(project, MonorepoRoot.Path).ConfigureAwait(false) is
                { } problem
            )
                offenders.Add($"{MonorepoRelative(project)}: {problem}");

        offenders
            .Should()
            .BeEmpty(
                "every project builds under the profile, which only a Directory.Build.props "
                    + "importing Trax.Analyzers/Trax.Analyzers.InRepo.props brings in; a nearer "
                    + "Directory.Build.props that neither imports it nor imports the one above cuts "
                    + "every project below it off. Import the parent with GetPathOfFileAbove, or add "
                    + $"the folder to {nameof(ProfileExempt)} with its reason. See {Adr}. "
                    + "Offenders:\n  "
                    + string.Join("\n  ", offenders)
            );
    }

    [Test]
    public void ProfileExemptions_StillExist()
    {
        ProfileExempt
            .Where(path => !Directory.Exists(MonorepoRoot.Combine(path)))
            .Should()
            .BeEmpty($"an exemption from the profile names a folder that exists. See {Adr}.");
    }

    [Test]
    public async Task ProfileProblem_FlagsADirectoryBuildPropsThatCutsTheChain()
    {
        var dir = Directory.CreateTempSubdirectory("trax-profile-chain-");
        try
        {
            var nested = Directory.CreateDirectory(Path.Combine(dir.FullName, "src", "Lib"));
            await File.WriteAllTextAsync(
                    Path.Combine(dir.FullName, "Directory.Build.props"),
                    "<Project><Import Project=\"../Trax.Analyzers/Trax.Analyzers.InRepo.props\" /></Project>"
                )
                .ConfigureAwait(false);
            var project = Path.Combine(nested.FullName, "Lib.csproj");
            await File.WriteAllTextAsync(project, "<Project Sdk=\"Microsoft.NET.Sdk\" />")
                .ConfigureAwait(false);

            (await ProfileProblemAsync(project, dir.FullName).ConfigureAwait(false))
                .Should()
                .BeNull("the root props imports it");

            await File.WriteAllTextAsync(
                    Path.Combine(dir.FullName, "src", "Directory.Build.props"),
                    "<Project><PropertyGroup /></Project>"
                )
                .ConfigureAwait(false);
            (await ProfileProblemAsync(project, dir.FullName).ConfigureAwait(false))
                .Should()
                .Contain("src/Directory.Build.props", "the nearer props imports neither");

            await File.WriteAllTextAsync(
                    Path.Combine(dir.FullName, "src", "Directory.Build.props"),
                    "<Project><Import Project=\"$([MSBuild]::GetPathOfFileAbove('Directory.Build.props', "
                        + "'$(MSBuildThisFileDirectory)../'))\" /></Project>"
                )
                .ConfigureAwait(false);
            (await ProfileProblemAsync(project, dir.FullName).ConfigureAwait(false))
                .Should()
                .BeNull("the nearer props imports the one above, which imports the profile");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [TestCase("Trax.Api/src/Trax.Api.Console.Terminal/Operations/Types.g.cs")]
    [TestCase("Trax.Api/src/Trax.Api.Console.Terminal/Operations/Documents/Runs.g.cs")]
    [TestCase(
        "Trax.Samples/samples/ChatService/Trax.Samples.ChatService.Data/Migrations/Initial.Designer.cs"
    )]
    [TestCase(
        "Trax.Cli/tests/Trax.Cli.Tests/IntegrationTests/OperationsConformance/Generated/Types.g.cs"
    )]
    [TestCase("Trax.StateMachine/dotnet/tests/Trax.StateMachine.Tests/Machines/Turnstile.g.cs")]
    public void GeneratedCodeIsAllowed_WhereAGeneratorWrites(string path) =>
        GeneratedCodeIsAllowed(MonorepoRoot.Combine(path)).Should().BeTrue();

    [TestCase("Trax.Core/src/Trax.Core/Train/Train.g.cs")]
    [TestCase("Trax.Api/src/Trax.Api/Services/Handler.designer.cs")]
    [TestCase("Trax.StateMachine/dotnet/src/Trax.StateMachine/Machines/Engine.cs")]
    public void GeneratedCodeIsAllowed_NotElsewhere(string path) =>
        GeneratedCodeIsAllowed(MonorepoRoot.Combine(path)).Should().BeFalse();

    [TestCase("x/Handler.cs", "// <auto-generated/>\nnamespace X;")]
    [TestCase("x/Handler.cs", "\uFEFF// <auto-generated />\nnamespace X;")]
    [TestCase("x/Handler.cs", "// Generated by a tool.\n// <auto-generated/>\nnamespace X;")]
    [TestCase("x/Handler.cs", "/* <auto-generated> */\nnamespace X;")]
    [TestCase("x/Handler.g.cs", "namespace X;")]
    [TestCase("x/Handler.Designer.cs", "namespace X;")]
    [TestCase("x/Handler.generated.cs", "namespace X;")]
    [TestCase("x/Handler.g.i.cs", "namespace X;")]
    public void IsGenerated_FlagsWhatTheCompilerTreatsAsGenerated(string path, string text) =>
        IsGenerated(path, text).Should().BeTrue();

    [TestCase("x/Handler.cs", "namespace X;\n// <auto-generated/>")]
    [TestCase("x/Handler.cs", "var header = \"// <auto-generated/>\";")]
    public void IsGenerated_LeavesAMarkerOutsideTheHeaderAlone(string path, string text) =>
        IsGenerated(path, text).Should().BeFalse();

    [TestCase("#pragma warning disable TRX0004")]
    [TestCase("#pragma warning disable CS1591, TRX0048")]
    [TestCase("#pragma warning disable RS0030 // the clock")]
    [TestCase("#pragma warning disable")]
    [TestCase("  #pragma warning disable // everything")]
    [TestCase("[SuppressMessage(\"Design\", \"TRX0051:Method is too long\")]")]
    [TestCase(
        "[System.Diagnostics.CodeAnalysis.SuppressMessage(\"Usage\", \"TRX0004\", Justification = \"(a) reason\")]"
    )]
    [TestCase("[SuppressMessage(\"Usage\", \"RS0031\")]")]
    public void Suppression_FlagsEveryFormASourceFileCanTake(string source) =>
        Suppression.IsMatch(source).Should().BeTrue();

    [TestCase("#pragma warning disable CS1591")]
    [TestCase("// TRX0004 is why this awaits with ConfigureAwait(false)")]
    [TestCase("#pragma warning restore TRX0004")]
    public void Suppression_LeavesOtherTextAlone(string source) =>
        Suppression.IsMatch(source).Should().BeFalse();

    [TestCase("<NoWarn>$(NoWarn);TRX0004</NoWarn>")]
    [TestCase("<NoWarn Condition=\"true\">TRX0048</NoWarn>")]
    [TestCase("<WarningsNotAsErrors>RS0030</WarningsNotAsErrors>")]
    [TestCase("<RunAnalyzers>false</RunAnalyzers>")]
    [TestCase("<RunAnalyzersDuringBuild>false</RunAnalyzersDuringBuild>")]
    [TestCase("<TraxAnalyzers>false</TraxAnalyzers>")]
    [TestCase("<TraxAnalyzersTests>false</TraxAnalyzersTests>")]
    [TestCase("<TraxAnalysisLevel>0</TraxAnalysisLevel>")]
    [TestCase("<GlobalAnalyzerConfigFiles Include=\"quiet.globalconfig\" />")]
    [TestCase("<EditorConfigFiles Include=\"quiet.editorconfig\" />")]
    [TestCase("<Analyzer Remove=\"@(Analyzer)\" />")]
    [TestCase("<AdditionalFiles Remove=\"BannedSymbols.txt\" />")]
    [TestCase("<ImportDirectoryBuildProps>false</ImportDirectoryBuildProps>")]
    public void OptOut_FlagsEveryFormABuildFileCanTake(string line) =>
        OptOut.IsMatch(line).Should().BeTrue();

    [TestCase("<NoWarn>$(NoWarn);CS1591</NoWarn>")]
    [TestCase("<TraxBanConsole>false</TraxBanConsole>")]
    [TestCase("<AdditionalFiles Include=\"stylecop.json\" />")]
    [TestCase("<Analyzer Include=\"tools/Local.dll\" />")]
    public void OptOut_LeavesOtherLinesAlone(string line) =>
        OptOut.IsMatch(line).Should().BeFalse();

    [TestCase("dotnet_diagnostic.TRX0004.severity = none")]
    [TestCase("dotnet_diagnostic.trx0004.severity = none")]
    [TestCase("dotnet_diagnostic.RS0030.severity = none")]
    [TestCase("dotnet_analyzer_diagnostic.severity = none")]
    [TestCase("generated_code = true")]
    public void NearerSetting_FlagsEveryFormAConfigurationCanTake(string line) =>
        NearerSetting.IsMatch(line).Should().BeTrue();

    private static bool ReasonAbove(string[] lines, int index)
    {
        // The reason may run over several comment lines; its first line carries the label.
        for (var i = index - 1; i >= 0 && lines[i].TrimStart().StartsWith('#'); i--)
        {
            if (Reason.IsMatch(lines[i]))
                return true;
        }

        return false;
    }

    private static bool CommentAbove(string[] lines, int index)
    {
        for (var i = index - 1; i >= 0; i--)
        {
            var line = lines[i].Trim();
            if (line.EndsWith("-->", StringComparison.Ordinal))
                return true;
            if (line.Length > 0 && !line.StartsWith('<'))
                continue;
            // Other switches and the group that holds them may sit between the reason and the switch.
            if (
                line.StartsWith("<Trax", StringComparison.Ordinal)
                || line.StartsWith("<PropertyGroup", StringComparison.Ordinal)
            )
                continue;

            return false;
        }

        return false;
    }

    private static IEnumerable<string> BuildFiles() =>
        Files("*.csproj")
            .Concat(Files("*.props"))
            .Concat(Files("*.targets"))
            .Where(file => !IsUnder(file, "Trax.Analyzers"));

    // Every file of that name in the repository, but build output, dependencies and the code
    // Trax.Analyzers copies from upstream (which is not under the profile, so it keeps upstream's
    // style and a sync stays a readable diff).
    private static IEnumerable<string> Files(string pattern) =>
        Directory
            .EnumerateFiles(MonorepoRoot.Path, pattern, SearchOption.AllDirectories)
            .Where(path =>
                !Skipped.Any(part =>
                    path.Contains(
                        $"{Path.DirectorySeparatorChar}{part}{Path.DirectorySeparatorChar}",
                        StringComparison.Ordinal
                    )
                ) && !IsUnder(path, "Trax.Analyzers")
            );

    private static readonly string[] Skipped = ["bin", "obj", "node_modules", ".git"];

    private static bool IsUnder(string path, string folder) =>
        path.StartsWith(
            MonorepoRoot.Combine(folder) + Path.DirectorySeparatorChar,
            StringComparison.Ordinal
        );

    private static bool IsSelf(string path) =>
        string.Equals(
            MonorepoRelative(path),
            "Trax.Core/tests/Trax.Core.Tests.Meta/Tests/AnalyzerProfileTests.cs",
            StringComparison.Ordinal
        );

    /// <summary>
    /// Where a generator writes code, each with the generator: the operations client
    /// <c>trax client</c> writes (Types.g.cs and Documents/), EF Core's migrations and model
    /// snapshot, a test fixture's checked-in generator output under <c>Generated/</c> (the book's
    /// shop's tests among them), the C# view
    /// of a machine the state-machine generator writes beside its tests, and the Ollo client the
    /// contract-schema sample generates.
    /// </summary>
    private static readonly Regex[] GeneratedCodePlaces =
    [
        OperationsClientOutput,
        MigrationsOutput,
        GeneratedFolder,
        MachineViewOutput,
        OlloClientOutput,
    ];

    /// <summary>
    /// Folders whose projects do not build under the profile, each with its reason.
    /// </summary>
    private static readonly string[] ProfileExempt =
    [
        // The Rider and ReSharper plugin targets .NET Framework against the JetBrains SDK and is
        // built by its own Gradle build, not by CI's folders; the profile's analyzers and bans are
        // built for and tested on the net10.0 build every CI folder runs.
        "Trax.Core/plugins/rider-resharper",
    ];

    private static bool GeneratedCodeIsAllowed(string path)
    {
        var relative = MonorepoRelative(path);
        return GeneratedCodePlaces.Any(place => place.IsMatch(relative));
    }

    /// <summary>
    /// Whether the compiler treats a file as generated: by its name, or by a comment in its header
    /// (the comments before the first line of code) saying <c>&lt;auto-generated</c>.
    /// </summary>
    private static bool IsGenerated(string path, string text)
    {
        if (GeneratedName.IsMatch(Path.GetFileName(path)))
            return true;

        foreach (var raw in text.TrimStart('\uFEFF').Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0)
                continue;
            if (
                !line.StartsWith("//", StringComparison.Ordinal)
                && !line.StartsWith("/*", StringComparison.Ordinal)
                && !line.StartsWith('*')
            )
                return false;
            if (line.Contains("<auto-generated", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Null when the Directory.Build.props chain above a project reaches the profile; otherwise
    /// what cuts it off.
    /// </summary>
    private static async Task<string?> ProfileProblemAsync(string project, string root)
    {
        var dir = Path.GetDirectoryName(project);
        while (dir is not null && dir.Length >= root.Length)
        {
            var props = Path.Combine(dir, "Directory.Build.props");
            dir = Path.GetDirectoryName(dir);
            if (!File.Exists(props))
                continue;

            var text = await File.ReadAllTextAsync(props).ConfigureAwait(false);
            if (
                text.Contains(
                    "Trax.Analyzers/Trax.Analyzers.InRepo.props",
                    StringComparison.Ordinal
                )
            )
                return null;
            if (!ImportsTheOneAbove.IsMatch(text))
                return $"{Path.GetRelativePath(root, props).Replace('\\', '/')} imports neither the profile nor the Directory.Build.props above it";
        }

        return "no Directory.Build.props above it imports the profile";
    }

    private static string MonorepoRelative(string path) =>
        Path.GetRelativePath(MonorepoRoot.Path, path).Replace('\\', '/');

    [GeneratedRegex(
        @"^dotnet_diagnostic\.(?<rule>[A-Z]+\d+)\.severity\s*=\s*(?<severity>\w+)$",
        RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 5_000
    )]
    private static partial Regex RuleSeverity { get; }

    [GeneratedRegex(
        @"^\s*# (Exempt|Deferred): \S",
        RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 5_000
    )]
    private static partial Regex Reason { get; }

    // A pragma that names a profile rule, or names nothing (and so disables every warning), and a
    // SuppressMessage attribute naming a profile rule anywhere in its arguments.
    [GeneratedRegex(
        @"#pragma\s+warning\s+disable(?:[^\r\n]*\b(?:TRX\d{4}|RS003[01])\b|\s*(?://[^\r\n]*)?$)|SuppressMessage\s*\((?:[^()]|\([^()]*\))*\b(?:TRX\d{4}|RS003[01])\b",
        RegexOptions.Multiline | RegexOptions.IgnoreCase,
        matchTimeoutMilliseconds: 5_000
    )]
    private static partial Regex Suppression { get; }

    [GeneratedRegex(
        @"<(?:NoWarn|WarningsNotAsErrors)\b[^>]*>[^<]*\b(?:TRX\d{4}|RS003[01])\b|<(?:RunAnalyzers|RunAnalyzersDuringBuild|TraxAnalyzers|TraxAnalyzersTests|ImportDirectoryBuildProps)\b[^>]*>\s*false\s*<|<TraxAnalysisLevel\b|<(?:GlobalAnalyzerConfigFiles|EditorConfigFiles)\b|<(?:Analyzer|AdditionalFiles)\b[^>]*\bRemove\s*=",
        RegexOptions.IgnoreCase,
        matchTimeoutMilliseconds: 5_000
    )]
    private static partial Regex OptOut { get; }

    [GeneratedRegex(
        @"\.(?:g|g\.i|designer|generated)\.cs$",
        RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 5_000
    )]
    private static partial Regex GeneratedName { get; }

    [GeneratedRegex(
        @"GetPathOfFileAbove\(\s*'Directory\.Build\.props'|Project=""[^""]*\.\./Directory\.Build\.props""",
        RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 5_000
    )]
    private static partial Regex ImportsTheOneAbove { get; }

    [GeneratedRegex(
        @"/Operations/(Documents/)?[^/]+\.g\.cs$",
        RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 5_000
    )]
    private static partial Regex OperationsClientOutput { get; }

    [GeneratedRegex(
        @"/Migrations/[^/]+\.cs$",
        RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 5_000
    )]
    private static partial Regex MigrationsOutput { get; }

    // A folder's tests, or the tests of the book's shop, a solution of its own inside Trax.Samples.
    [GeneratedRegex(
        @"^[^/]+/(book/[^/]+/)?tests/.+/Generated/",
        RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 5_000
    )]
    private static partial Regex GeneratedFolder { get; }

    [GeneratedRegex(
        @"^[^/]+(/dotnet)?/tests/.+/Machines/[^/]+\.g\.cs$",
        RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 5_000
    )]
    private static partial Regex MachineViewOutput { get; }

    [GeneratedRegex(
        @"^Trax\.Samples/tests/Trax\.Samples\.ContractSchema\.E2E/Ollo/Client/(Documents/)?[^/]+\.g\.cs$",
        RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 5_000
    )]
    private static partial Regex OlloClientOutput { get; }

    [GeneratedRegex(
        @"<TraxBan\w+\b[^>]*>\s*false\s*<",
        RegexOptions.IgnoreCase,
        matchTimeoutMilliseconds: 5_000
    )]
    private static partial Regex BanSwitch { get; }

    [GeneratedRegex(
        @"^\s*(?:dotnet_diagnostic\.(?:TRX\d{4}|RS003[01])\.|dotnet_analyzer_diagnostic\.|generated_code\s*=)",
        RegexOptions.Multiline | RegexOptions.IgnoreCase,
        matchTimeoutMilliseconds: 5_000
    )]
    private static partial Regex NearerSetting { get; }
}
