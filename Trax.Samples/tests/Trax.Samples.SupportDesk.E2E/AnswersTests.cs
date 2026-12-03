using System.Diagnostics;
using System.Reflection;
using AwesomeAssertions;
using Trax.Core.Extensions;
using Trax.Samples.SupportDesk.Api.Deciders;

namespace Trax.Samples.SupportDesk.E2E;

/// <summary>
/// The answers recorded in <c>features/*.answers</c> still stand, and meet the route decision's <c>Eval: at least</c>
/// floor, as <c>trax machine eval --check</c> and <c>trax machine from-gherkin --check</c> check them: a reworded
/// question or option, an edited message, or a scenario added or removed makes them stale. They are the keyword
/// decider's answers, so the model they were recorded with is checked too. The trax tool this commit builds is run as
/// its own process, as CI would run it.
/// </summary>
public class AnswersTests
{
    private static string Features => Path.Combine(AppContext.BaseDirectory, "features");

    private static string Machines => Path.Combine(AppContext.BaseDirectory, "machines");

    [Test]
    [CancelAfter(120_000)]
    public async Task The_recorded_answers_stand_and_meet_the_floor(
        CancellationToken cancellationToken
    )
    {
        var (exit, output) = await TraxAsync(
                cancellationToken,
                "machine",
                "eval",
                "--features",
                Features,
                "--check",
                "--model",
                KeywordTriage.Model
            )
            .ConfigureAwait(false);

        exit.Should().Be(0, output);
        output
            .Should()
            .Contain(
                "ticket-route: 8 of 9 routed as the features say (0.89); Eval: at least 0.8 is met."
            );
    }

    [Test]
    [CancelAfter(120_000)]
    public async Task From_gherkin_check_passes_with_the_answers_beside_the_features(
        CancellationToken cancellationToken
    )
    {
        var (exit, output) = await TraxAsync(
                cancellationToken,
                "machine",
                "from-gherkin",
                "--features",
                Features,
                "--out",
                Machines,
                "--check"
            )
            .ConfigureAwait(false);

        exit.Should().Be(0, output);
    }

    // Runs the trax tool built beside this suite, and answers its exit code and everything it wrote.
    private static async Task<(int Exit, string Output)> TraxAsync(
        CancellationToken cancellationToken,
        params string[] args
    )
    {
        var tool = typeof(AnswersTests)
            .Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(a => string.Equals(a.Key, "TraxTool", StringComparison.Ordinal))
            .Value.NotNull();
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(tool);
        foreach (var arg in args)
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start).NotNull();
        var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        return (
            process.ExitCode,
            await stdout.ConfigureAwait(false) + await stderr.ConfigureAwait(false)
        );
    }
}
