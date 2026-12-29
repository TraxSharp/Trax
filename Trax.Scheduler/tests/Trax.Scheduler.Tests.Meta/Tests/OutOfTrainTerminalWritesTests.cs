using AwesomeAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Trax.Scheduler.Tests.Meta.Tests;

/// <summary>
/// A run moved to <c>Failed</c> or <c>Cancelled</c> with no train running publishes nothing on
/// its own: a subscriber following the run waits forever unless the write's caller publishes the
/// outcome through <c>OutOfTrainOutcomes</c> or <c>DeferredOutcomeEvents</c>. And the failure text
/// such a write stores is bounded and redacted only when it comes from <c>Metadata.AddException</c>.
/// Every such write in <c>src</c> is listed here with where its outcome is published, and every
/// failure text written outside <c>Metadata</c> is listed with where it comes from.
///
/// <para>Not ADR-enforcing: it holds new code to the contract <c>OutOfTrainOutcomes</c> and
/// <c>Metadata.AddException</c> already document, a tripwire for a bug that shipped once, not a
/// choice between designs.</para>
/// </summary>
/// <remarks>
/// The scan is syntactic: it sees a write of the literal state (<c>x.TrainState =
/// TrainState.Failed</c>, <c>SetProperty(m =&gt; m.TrainState, TrainState.Cancelled)</c>) and of
/// <c>FailureReason</c> or <c>StackTrace</c>, not a state computed elsewhere and written through
/// a variable.
/// </remarks>
[TestFixture]
public class OutOfTrainTerminalWritesTests
{
    /// <summary>
    /// The methods allowed to write a terminal state, as <c>file::Type.Method</c>, each with the
    /// files that publish its outcome once the write commits.
    /// </summary>
    private static readonly Dictionary<string, string[]> TerminalWriteSites = new(
        StringComparer.Ordinal
    )
    {
        ["src/Trax.Runner.Lambda/TraxLambdaFunction.cs::TraxLambdaFunction.CancelPendingAsync"] =
        [
            "src/Trax.Runner.Lambda/TraxLambdaFunction.cs",
        ],
        [
            "src/Trax.Scheduler/Services/Operations/OperationsService.cs::OperationsService.FailUnsubmittedRunAsync"
        ] = ["src/Trax.Scheduler/Services/Operations/OperationsService.cs"],
        [
            "src/Trax.Scheduler/Services/SchedulerStartupService/SchedulerStartupService.cs::SchedulerStartupService.FailStuckRunsAsync"
        ] = ["src/Trax.Scheduler/Services/SchedulerStartupService/SchedulerStartupService.cs"],
        [
            "src/Trax.Scheduler/Trains/JobDispatcher/Junctions/DispatchJobsJunction.cs::DispatchJobsJunction.RecordUnreadableInputAsync"
        ] = ["src/Trax.Scheduler/Trains/JobDispatcher/Junctions/DispatchJobsJunction.cs"],
        [
            "src/Trax.Scheduler/Trains/JobDispatcher/Junctions/DispatchJobsJunction.cs::DispatchJobsJunction.FailPendingRunAsync"
        ] = ["src/Trax.Scheduler/Trains/JobDispatcher/Junctions/DispatchJobsJunction.cs"],
        [
            "src/Trax.Scheduler/Trains/JobRunner/Junctions/LoadMetadataJunction.cs::LoadMetadataJunction.RecordCancelledBeforeStartAsync"
        ] = ["src/Trax.Scheduler/Trains/JobRunner/Junctions/LoadMetadataJunction.cs"],
        // The reapers' one statement; each reaper defers its outcomes to the polling service.
        [
            "src/Trax.Scheduler/Trains/ManifestManager/Utilities/ReapedRuns.cs::ReapedRuns.FailAsync"
        ] =
        [
            "src/Trax.Scheduler/Trains/ManifestManager/Junctions/ReapStaleInProgressMetadataJunction.cs",
            "src/Trax.Scheduler/Trains/ManifestManager/Junctions/ReapStalePendingMetadataJunction.cs",
        ],
    };

    /// <summary>
    /// The methods allowed to write <c>FailureReason</c> or <c>StackTrace</c> themselves, as
    /// <c>file::Type.Method</c>, with where the text comes from.
    /// </summary>
    private static readonly Dictionary<string, string> FailureTextSites = new(
        StringComparer.Ordinal
    )
    {
        [
            "src/Trax.Scheduler/Services/Operations/OperationsService.cs::OperationsService.FailUnsubmittedRunAsync"
        ] = "copied from a Metadata that AddException filled",
        [
            "src/Trax.Scheduler/Services/SchedulerStartupService/SchedulerStartupService.cs::SchedulerStartupService.FailStuckRunsAsync"
        ] = "a fixed sentence",
        [
            "src/Trax.Scheduler/Trains/JobDispatcher/Junctions/DispatchJobsJunction.cs::DispatchJobsJunction.FailPendingRunAsync"
        ] = "copied from DescribeFailure, which calls AddException",
        [
            "src/Trax.Scheduler/Trains/ManifestManager/Utilities/ReapedRuns.cs::ReapedRuns.FailAsync"
        ] = "the reaper's fixed sentence",
    };

    [Test]
    public async Task Every_terminal_write_outside_a_train_is_listed_with_its_publisher()
    {
        var scan = await ScanAsync().ConfigureAwait(false);

        scan.TerminalWrites.Except(TerminalWriteSites.Keys, StringComparer.Ordinal)
            .Should()
            .BeEmpty(
                "a run failed or cancelled with no train running is never published unless its "
                    + "caller publishes it through OutOfTrainOutcomes or DeferredOutcomeEvents; "
                    + "publish it, then list the method here with the file that does"
            );
        TerminalWriteSites
            .Keys.Except(scan.TerminalWrites, StringComparer.Ordinal)
            .Should()
            .BeEmpty("a stale entry would let a new method of that name in unseen");
    }

    [Test]
    public async Task Every_listed_publisher_publishes()
    {
        var silent = new List<string>();
        foreach (var (site, files) in TerminalWriteSites)
        foreach (var file in files)
            if (!await PublishesAsync(RepoRoot.Combine(file)).ConfigureAwait(false))
                silent.Add($"{site} -> {file}");

        silent
            .Should()
            .BeEmpty("each listed publisher calls OutOfTrainOutcomes or DeferredOutcomeEvents");
    }

    [Test]
    public async Task Failure_text_is_written_only_through_AddException_or_from_what_it_wrote()
    {
        var scan = await ScanAsync().ConfigureAwait(false);

        scan.FailureTextWrites.Select(w => w.Site)
            .Distinct(StringComparer.Ordinal)
            .Except(FailureTextSites.Keys, StringComparer.Ordinal)
            .Should()
            .BeEmpty(
                "Metadata.AddException bounds and redacts what a run's failure stores; record a "
                    + "failure with it, or list the method here with where its text comes from"
            );
        FailureTextSites
            .Keys.Except(scan.FailureTextWrites.Select(w => w.Site), StringComparer.Ordinal)
            .Should()
            .BeEmpty("a stale entry would let a new method of that name in unseen");
        scan.FailureTextWrites.Where(w => !IsCopiedOrFixed(w.Value))
            .Select(w => w.Site + ": " + w.Value.ToFullString())
            .Should()
            .BeEmpty(
                "a listed write stores a fixed sentence, a variable, or a FailureReason or "
                    + "StackTrace that AddException wrote; an exception's own Message or "
                    + "ToString() is unredacted and unbounded"
            );
    }

    private static async Task<bool> PublishesAsync(string file)
    {
        if (!File.Exists(file))
            return false;
        var text = await File.ReadAllTextAsync(file).ConfigureAwait(false);
        return text.Contains("OutOfTrainOutcomes", StringComparison.Ordinal)
            || text.Contains("DeferredOutcomeEvents", StringComparison.Ordinal);
    }

    private static bool IsCopiedOrFixed(ExpressionSyntax value) =>
        value switch
        {
            LiteralExpressionSyntax => true,
            IdentifierNameSyntax => true,
            MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText
                is "FailureReason"
                    or "StackTrace",
            _ => false,
        };

    private sealed record Scan(
        HashSet<string> TerminalWrites,
        List<(string Site, ExpressionSyntax Value)> FailureTextWrites
    );

    private static async Task<Scan> ScanAsync()
    {
        var terminal = new HashSet<string>(StringComparer.Ordinal);
        var text = new List<(string, ExpressionSyntax)>();
        foreach (var file in SourceFiles.CSharp("src"))
        {
            var rel = RepoRoot.Relative(file).Replace('\\', '/');
            var root = await CSharpSyntaxTree
                .ParseText(await File.ReadAllTextAsync(file).ConfigureAwait(false))
                .GetRootAsync()
                .ConfigureAwait(false);
            foreach (var node in root.DescendantNodes())
            {
                if (Written(node) is not ({ } property, { } value))
                    continue;
                var site = $"{rel}::{ContainingMember(node)}";
                if (string.Equals(property, "TrainState", StringComparison.Ordinal))
                {
                    if (IsTerminal(value))
                        terminal.Add(site);
                }
                else if (!IsMetadataItself(node))
                    text.Add((site, value));
            }
        }
        return new Scan(terminal, text);
    }

    /// <summary>
    /// The property and value of <c>x.P = v</c> or <c>SetProperty(m =&gt; m.P, v)</c>, for a
    /// property this guard watches.
    /// </summary>
    private static (string? Property, ExpressionSyntax? Value) Written(SyntaxNode node)
    {
        var (property, value) = node switch
        {
            AssignmentExpressionSyntax { Left: MemberAccessExpressionSyntax left } assignment => (
                left.Name.Identifier.ValueText,
                assignment.Right
            ),
            InvocationExpressionSyntax
            {
                Expression: MemberAccessExpressionSyntax
                {
                    Name.Identifier.ValueText: "SetProperty",
                },
                ArgumentList.Arguments: [var selector, var argument],
            }
                when selector.Expression
                    is SimpleLambdaExpressionSyntax { Body: MemberAccessExpressionSyntax body } => (
                body.Name.Identifier.ValueText,
                argument.Expression
            ),
            _ => (null, null),
        };
        return property is "TrainState" or "FailureReason" or "StackTrace"
            ? (property, value)
            : (null, null);
    }

    private static bool IsTerminal(ExpressionSyntax value) =>
        value
            is MemberAccessExpressionSyntax
            {
                Expression: IdentifierNameSyntax { Identifier.ValueText: "TrainState" },
                Name.Identifier.ValueText: "Failed" or "Cancelled",
            };

    private static bool IsMetadataItself(SyntaxNode node) =>
        node.Ancestors().OfType<BaseTypeDeclarationSyntax>().FirstOrDefault()
            is { Identifier.ValueText: "Metadata" };

    private static string ContainingMember(SyntaxNode node)
    {
        var type = node.Ancestors().OfType<BaseTypeDeclarationSyntax>().FirstOrDefault();
        var member = node.Ancestors()
            .OfType<MemberDeclarationSyntax>()
            .FirstOrDefault(m =>
                m
                    is MethodDeclarationSyntax
                        or ConstructorDeclarationSyntax
                        or PropertyDeclarationSyntax
            );
        var name = member switch
        {
            MethodDeclarationSyntax m => m.Identifier.ValueText,
            ConstructorDeclarationSyntax => ".ctor",
            PropertyDeclarationSyntax p => p.Identifier.ValueText,
            _ => "<field or other>",
        };
        return $"{type?.Identifier.ValueText}.{name}";
    }
}
