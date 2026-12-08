using AwesomeAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Trax.Core.Extensions;

namespace Trax.Scheduler.Tests.Meta.Tests;

/// <summary>
/// A work queue row is written directly only by system-initiated enqueues (the ManifestManager,
/// and dormant dependents a parent train activates with input its own code chose) and by
/// <c>ITraxScheduler</c>'s actions on existing manifests (trigger, group trigger, dead-letter
/// requeue). Everything a caller enqueues goes through <c>ITrainExecutionService.QueueAsync</c>,
/// which applies the train's authorization, its <c>OnQueue</c> hook and its subject key. The
/// manifest trigger and dead-letter requeue build their row themselves, so every path in
/// Trax.Scheduler that reaches them authorizes the caller for the manifest's train first.
/// Guards Trax.Docs/adr/0017-a-callers-enqueue-goes-through-the-mediator.md.
/// </summary>
[TestFixture]
[Property("adr", "Trax.Docs/adr/0017-a-callers-enqueue-goes-through-the-mediator.md")]
public class WorkQueueCreationSitesTests
{
    private const string Adr = "Trax.Docs/adr/0017-a-callers-enqueue-goes-through-the-mediator.md";

    private const string TraxSchedulerFile =
        "src/Trax.Scheduler/Services/TraxScheduler/TraxScheduler.cs";

    /// <summary>
    /// The methods allowed to build a row themselves, as <c>file::Type.Method</c>: none enqueues
    /// a train and input a caller chose at request time. A new <c>WorkQueue.Create</c> anywhere
    /// else, including a new method in one of these files, fails.
    /// </summary>
    private static readonly HashSet<string> ManifestSites = new(StringComparer.Ordinal)
    {
        // The ManifestManager's scheduled enqueue: no caller at all.
        "src/Trax.Scheduler/Trains/ManifestManager/Junctions/CreateWorkQueueEntriesJunction.cs::CreateWorkQueueEntriesJunction.CreateEntry",
        // Dormant dependents activated by their parent's run: no caller at all.
        "src/Trax.Scheduler/Services/DormantDependentContext/DormantDependentContext.cs::DormantDependentContext.CreateActivationEntry",
        // Triggering a manifest (or a group's manifests) early and re-queueing a dead letter: the
        // caller picks which manifest, never the train or the input. ITraxScheduler is public
        // host API, reached from the admin surfaces and from a host's own background code, so
        // every path to these two authorizes per train (Every_enqueue_path_authorizes).
        $"{TraxSchedulerFile}::TraxScheduler.CreateTriggerEntry",
        $"{TraxSchedulerFile}::TraxScheduler.CreateWorkQueueFromDeadLetter",
    };

    /// <summary>The class whose methods are the per-train check a caller's path must make.</summary>
    private const string AuthorizationClass = "CallerTrainAuthorization";

    [Test]
    public async Task Only_manifest_enqueues_build_a_work_queue_row_directly()
    {
        var sites = await CreateSitesAsync().ConfigureAwait(false);

        sites
            .Except(ManifestSites, StringComparer.Ordinal)
            .Should()
            .BeEmpty(
                "a caller's enqueue must go through ITrainExecutionService.QueueAsync so the "
                    + "train's authorization, OnQueue hook and subject key apply; a hand-built "
                    + $"row skips all three. See {Adr}"
            );
    }

    [Test]
    public async Task Every_listed_manifest_site_still_exists()
    {
        var sites = await CreateSitesAsync().ConfigureAwait(false);

        ManifestSites
            .Except(sites, StringComparer.Ordinal)
            .Should()
            .BeEmpty(
                "a stale allow-list entry would let a new method of that name skip the check. "
                    + $"See {Adr}"
            );
    }

    /// <summary>Every <c>WorkQueue.Create</c> under <c>src</c>, as <c>file::Type.Method</c>.</summary>
    private static async Task<HashSet<string>> CreateSitesAsync()
    {
        var sites = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in SourceFiles.CSharp("src"))
        {
            var rel = RepoRoot.Relative(file).Replace('\\', '/');
            var root = await CSharpSyntaxTree
                .ParseText(await File.ReadAllTextAsync(file).ConfigureAwait(false))
                .GetRootAsync()
                .ConfigureAwait(false);
            foreach (var call in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
                if (IsWorkQueueCreate(call))
                    sites.Add($"{rel}::{ContainingMember(call)}");
        }
        return sites;
    }

    /// <summary>
    /// Every method in Trax.Scheduler a caller can reach (public, or internal with no caller in
    /// the project) that leads to <c>TraxScheduler</c>'s trigger or requeue row authorizes the
    /// caller on the way: it calls <c>CallerTrainAuthorization</c>, or a helper that does and
    /// builds no row itself, before the walk reaches the row. Internal and private methods with
    /// callers are checked through those callers.
    /// </summary>
    /// <remarks>
    /// The walk is over the project's own source, bound by Roslyn, so it follows calls and
    /// method groups between classes (<c>OperationsService</c> into <c>TraxScheduler</c>) but
    /// not through an interface or a delegate stored elsewhere. It does not check the order of
    /// the calls inside a method: a method that authorizes after it queues passes.
    /// </remarks>
    [Test]
    public async Task Every_enqueue_path_authorizes()
    {
        var walk = await CallWalk
            .BuildAsync(
                SourceFiles.CSharp("src/Trax.Scheduler"),
                ManifestSites
                    .Where(s => s.StartsWith(TraxSchedulerFile + "::", StringComparison.Ordinal))
                    .Select(s => s[(s.IndexOf("::", StringComparison.Ordinal) + 2)..])
                    .ToHashSet(StringComparer.Ordinal),
                AuthorizationClass
            )
            .ConfigureAwait(false);

        // The walk sees the paths it should: a guard whose binding lost the calls would pass
        // everything.
        walk.ReachesRow("TraxScheduler.TriggerAsync")
            .Should()
            .BeTrue("TriggerAsync queues a manifest's trigger row; the walk lost the call");
        walk.ReachesRow("TraxScheduler.RequeueAllDeadLettersAsync")
            .Should()
            .BeTrue("RequeueAllDeadLettersAsync queues requeue rows; the walk lost the call");
        walk.ReachesRow("OperationsService.TriggerManifestAsync")
            .Should()
            .BeTrue(
                "the operations service triggers through TraxScheduler; the walk lost the call"
            );

        walk.UnauthorizedPaths()
            .Should()
            .BeEmpty(
                "a manifest trigger or dead-letter requeue starts a run of the manifest's train, "
                    + "so the caller is authorized for that train as a queue of it would be; call "
                    + $"AuthorizeCallerAsync or CallerTrainAuthorization on the path. See {Adr}"
            );
    }

    private static bool IsWorkQueueCreate(InvocationExpressionSyntax call) =>
        call.Expression
            is MemberAccessExpressionSyntax
            {
                Name.Identifier.ValueText: "Create",
                Expression: var target,
            }
        && target
            is IdentifierNameSyntax { Identifier.ValueText: "WorkQueue" }
                or MemberAccessExpressionSyntax { Name.Identifier.ValueText: "WorkQueue" };

    private static string ContainingMember(SyntaxNode node)
    {
        var type = node.Ancestors().OfType<BaseTypeDeclarationSyntax>().FirstOrDefault();
        var member = node.Ancestors().OfType<MemberDeclarationSyntax>().FirstOrDefault();
        var name = member switch
        {
            MethodDeclarationSyntax m => m.Identifier.ValueText,
            ConstructorDeclarationSyntax => ".ctor",
            PropertyDeclarationSyntax p => p.Identifier.ValueText,
            _ => "<field or other>",
        };
        return $"{type?.Identifier.ValueText}.{name}";
    }

    /// <summary>The project's methods, the methods each one names, and the walk over them.</summary>
    private sealed class CallWalk
    {
        private readonly Dictionary<IMethodSymbol, HashSet<IMethodSymbol>> _callees;
        private readonly Dictionary<IMethodSymbol, bool> _reaches = new(
            SymbolEqualityComparer.Default
        );
        private readonly Dictionary<IMethodSymbol, bool> _authorizes = new(
            SymbolEqualityComparer.Default
        );
        private readonly HashSet<string> _rows;
        private readonly string _authorizationClass;

        private CallWalk(
            Dictionary<IMethodSymbol, HashSet<IMethodSymbol>> callees,
            HashSet<string> rows,
            string authorizationClass
        )
        {
            _callees = callees;
            _rows = rows;
            _authorizationClass = authorizationClass;
        }

        public static async Task<CallWalk> BuildAsync(
            IEnumerable<string> files,
            HashSet<string> rows,
            string authorizationClass
        )
        {
            var trees = await ParseAsync(files).ConfigureAwait(false);
            var compilation = CSharpCompilation.Create(
                "Trax.Scheduler",
                trees,
                References(),
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary,
                    nullableContextOptions: NullableContextOptions.Enable
                )
            );

            var callees = new Dictionary<IMethodSymbol, HashSet<IMethodSymbol>>(
                SymbolEqualityComparer.Default
            );
            foreach (var tree in trees)
            {
                var model = compilation.GetSemanticModel(tree);
                var root = await tree.GetRootAsync().ConfigureAwait(false);
                foreach (var method in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
                    if (model.GetDeclaredSymbol(method) is { } symbol)
                        callees[symbol] = Named(model, method);
            }

            return new CallWalk(callees, rows, authorizationClass);
        }

        private static async Task<List<SyntaxTree>> ParseAsync(IEnumerable<string> files)
        {
            var options = new CSharpParseOptions(LanguageVersion.Latest);
            var trees = new List<SyntaxTree>
            {
                CSharpSyntaxTree.ParseText(
                    """
                    global using System;
                    global using System.Collections.Generic;
                    global using System.IO;
                    global using System.Linq;
                    global using System.Net.Http;
                    global using System.Threading;
                    global using System.Threading.Tasks;
                    """,
                    options
                ),
            };
            foreach (var file in files)
                trees.Add(
                    CSharpSyntaxTree.ParseText(
                        await File.ReadAllTextAsync(file).ConfigureAwait(false),
                        options,
                        path: file
                    )
                );
            return trees;
        }

        // Everything the test host loaded except the compiled Trax.Scheduler, whose types the
        // source declares again.
        private static IEnumerable<MetadataReference> References() =>
            ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES").NotNull())
                .Split(Path.PathSeparator)
                .Where(path =>
                    !string.Equals(
                        Path.GetFileName(path),
                        "Trax.Scheduler.dll",
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                .Select(path => MetadataReference.CreateFromFile(path));

        /// <summary>The methods <paramref name="method"/> calls or names as a method group.</summary>
        private static HashSet<IMethodSymbol> Named(
            SemanticModel model,
            MethodDeclarationSyntax method
        )
        {
            var named = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
            foreach (var name in method.DescendantNodes().OfType<SimpleNameSyntax>())
            {
                var info = model.GetSymbolInfo(name);
                IEnumerable<ISymbol> candidates = info.Symbol is { } bound
                    ? [bound]
                    : info.CandidateSymbols;
                foreach (var candidate in candidates.OfType<IMethodSymbol>())
                    named.Add(candidate.ReducedFrom ?? candidate.OriginalDefinition);
            }
            return named;
        }

        public bool ReachesRow(string typeAndMethod) =>
            _callees.Keys.Any(m =>
                string.Equals(Name(m), typeAndMethod, StringComparison.Ordinal) && Reaches(m)
            );

        public List<string> UnauthorizedPaths()
        {
            var paths = new List<string>();
            foreach (var entry in _callees.Keys.Where(m => IsEntry(m) && !IsRow(m)))
            {
                var path = UnauthorizedPath(entry, [], NewSet());
                if (path is not null)
                    paths.Add(string.Join(" -> ", path.Select(Name)));
            }
            return paths.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        }

        private bool IsEntry(IMethodSymbol method) =>
            method.DeclaredAccessibility switch
            {
                Accessibility.Private => false,
                Accessibility.Internal or Accessibility.ProtectedAndInternal => !_callees.Any(
                    pair =>
                        !SymbolEqualityComparer.Default.Equals(pair.Key, method)
                        && pair.Value.Contains(method)
                ),
                _ => true,
            };

        private List<IMethodSymbol>? UnauthorizedPath(
            IMethodSymbol method,
            List<IMethodSymbol> path,
            HashSet<IMethodSymbol> seen
        )
        {
            if (!seen.Add(method))
                return null;
            List<IMethodSymbol> here = [.. path, method];
            if (IsRow(method))
                return here;
            if (Authorizes(method, NewSet()))
                return null;
            foreach (var callee in Callees(method))
                if (UnauthorizedPath(callee, here, seen) is { } found)
                    return found;
            return null;
        }

        private bool Reaches(IMethodSymbol method) => Reaches(method, NewSet());

        private bool Reaches(IMethodSymbol method, HashSet<IMethodSymbol> visiting)
        {
            if (_reaches.TryGetValue(method, out var known))
                return known;
            if (IsRow(method))
                return _reaches[method] = true;
            if (!visiting.Add(method))
                return false;
            var result = Callees(method).Any(c => Reaches(c, visiting));
            visiting.Remove(method);
            return _reaches[method] = result;
        }

        /// <summary>
        /// Calls the per-train check, or a helper that does and builds no row itself (one that
        /// does is followed by the walk instead).
        /// </summary>
        private bool Authorizes(IMethodSymbol method, HashSet<IMethodSymbol> visiting)
        {
            if (_authorizes.TryGetValue(method, out var known))
                return known;
            if (!visiting.Add(method))
                return false;
            var named = _callees.GetValueOrDefault(method) ?? [];
            var result =
                named.Any(c =>
                    string.Equals(
                        c.ContainingType.Name,
                        _authorizationClass,
                        StringComparison.Ordinal
                    )
                ) || Callees(method).Any(c => !Reaches(c) && Authorizes(c, visiting));
            visiting.Remove(method);
            return _authorizes[method] = result;
        }

        private IEnumerable<IMethodSymbol> Callees(IMethodSymbol method) =>
            (_callees.GetValueOrDefault(method) ?? []).Where(c =>
                _callees.ContainsKey(c) && !SymbolEqualityComparer.Default.Equals(c, method)
            );

        private static HashSet<IMethodSymbol> NewSet() => new(SymbolEqualityComparer.Default);

        private bool IsRow(IMethodSymbol method) => _rows.Contains(Name(method));

        private static string Name(IMethodSymbol method) =>
            $"{method.ContainingType.Name}.{method.Name}";
    }
}
