using System.Globalization;

namespace Trax.Samples.Tests.Meta.Tests;

/// <summary>
/// Tests wait on the condition that means the work finished, not on a duration.
///
/// <para>Enforces <c>Trax.Docs/adr/0006-tests-synchronise-on-a-signal.md</c>.</para>
/// </summary>
[Property("adr", "Trax.Docs/adr/0006-tests-synchronise-on-a-signal.md")]
[TestFixture]
public partial class NoFixedTaskDelayTests
{
    /// <summary>
    /// Pre-existing offenders that pre-date the determinism convention. Each entry is a
    /// repo-relative path with its current offender count. New code MUST NOT add fixed-duration
    /// Task.Delay / Thread.Sleep to these files. To remove an entry: refactor the test to
    /// synchronise on the completion signal (TaskCompletionSource, polling) as in Trax.Docs/contributing/test-conventions.md >
    /// Determinism, then delete the entry.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, int> BaselineOffenders = new Dictionary<
        string,
        int
    >(StringComparer.Ordinal)
    {
        ["tests/Trax.Samples.EnergyHub.E2E/Utilities/TrainStatePoller.cs"] = 2,
        ["tests/Trax.Samples.ChatService.E2E/ChatApiTests/CreateChatRoomTests.cs"] = 1,
        ["tests/Trax.Samples.ChatService.E2E/ChatApiTests/JoinChatRoomTests.cs"] = 1,
        ["tests/Trax.Samples.ChatService.E2E/ChatApiTests/SendMessageTests.cs"] = 1,
        ["tests/Trax.Samples.ChatService.E2E/E2ETests/ChatServiceE2ETests.cs"] = 1,
        ["tests/Trax.Samples.EnergyHub.E2E/Fixtures/SharedHubSetup.cs"] = 1,
    };

    [Test]
    public void TestSources_DoNotIntroduce_NewFixedDelays()
    {
        var newOffenders = new List<string>();
        var fileOffenderCounts = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var file in SourceFiles.CSharp(TestRoots.All))
        {
            if (file.EndsWith("NoFixedTaskDelayTests.cs", StringComparison.Ordinal))
                continue;

            var raw = File.ReadAllText(file);
            var rel = RepoRoot.Relative(file).Replace('\\', '/');
            var count = CountDelays(raw, rel, newOffenders);

            if (count > 0)
                fileOffenderCounts[rel] = count;
        }

        newOffenders
            .Should()
            .BeEmpty(
                "Trax.Docs/contributing/test-conventions.md > Determinism forbids fixed-duration Task.Delay / Thread.Sleep in tests. "
                    + "Synchronise on the completion signal (TaskCompletionSource, polling) with a "
                    + "generous timeout. If a fixed delay is legitimately required, add a justification "
                    + "comment containing 'determinism:', 'allowed-delay:', 'measuring-interval:', or "
                    + "'negative-wait:' on the same line or up to 3 lines above. New offenders:\n  "
                    + string.Join("\n  ", newOffenders)
            );

        var regressions = BaselineRegressions(fileOffenderCounts);

        regressions
            .Should()
            .BeEmpty(
                "A grandfathered file's fixed-delay count differs from its baseline. A file that "
                    + "gained one: synchronise the new code on its completion signal instead. A file "
                    + "that lost some: lower its BaselineOffenders count to match, or remove the "
                    + "entry at zero, so the cleanup cannot be undone quietly. Differences:\n  "
                    + string.Join("\n  ", regressions)
            );
    }

    // The unjustified fixed delays in one file; each in a file with no baseline is a new offender.
    private static int CountDelays(string raw, string rel, List<string> newOffenders)
    {
        var lines = raw.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var stripped = SourceText.StripCommentsAndStrings(raw);
        var strippedLines = stripped.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

        var count = 0;

        for (var i = 0; i < strippedLines.Length; i++)
        {
            if (!DelayCall.IsMatch(strippedLines[i]))
                continue;
            if (HasJustification(lines, i))
                continue;

            count++;
            if (!BaselineOffenders.ContainsKey(rel))
                newOffenders.Add(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{rel}:{i + 1}  -> {lines[i].Trim()}"
                    )
                );
        }

        return count;
    }

    // Every grandfathered file whose fixed-delay count is not its baseline.
    private static List<string> BaselineRegressions(Dictionary<string, int> fileOffenderCounts)
    {
        var regressions = new List<string>();
        foreach (var (path, baselineCount) in BaselineOffenders)
        {
            var actual = fileOffenderCounts.TryGetValue(path, out var c) ? c : 0;
            if (actual != baselineCount)
                regressions.Add(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{path}: baseline={baselineCount}, actual={actual} ({actual - baselineCount:+#;-#})"
                    )
                );
        }

        return regressions;
    }

    private static bool HasJustification(string[] lines, int delayLineIndex)
    {
        var from = Math.Max(0, delayLineIndex - 3);
        for (var j = from; j <= delayLineIndex; j++)
        {
            if (Justification.IsMatch(lines[j]))
                return true;
        }
        return false;
    }

    [GeneratedRegex(
        @"\b(Task\.Delay|Thread\.Sleep)\s*\(",
        RegexOptions.Compiled | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex DelayCall { get; }

    [GeneratedRegex(
        @"(?i)(determinism:|allowed-delay:|measuring-interval:|negative-wait:)",
        RegexOptions.Compiled | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex Justification { get; }
}
