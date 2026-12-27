using System.Text.Json.Nodes;

namespace ShopfrontRecordings;

// What the release recording must show for the website to say what it says: the drain stopped
// new work and finished, the runs it found busy were the old worker's and ended before the new
// version started, and every run started after it was the new worker's, after the drain ended.
internal static class ReleaseChecks
{
    public static void Check(JsonObject recording)
    {
        var drained = Said(recording, "drain", "Drained:");
        Assert.That(drained, Is.Not.Null, "the drain never said it drained");
        Assert.That(
            Said(recording, "drain", "Nothing is busy"),
            Is.Not.Null,
            "the drain did not finish"
        );
        Assert.That(
            Said(recording, "resume", "The deploy's drain is ended"),
            Is.Not.Null,
            "the resume did not end the drain"
        );
        Assert.That(
            At(recording, "hub v2", "starting"),
            Is.GreaterThanOrEqualTo(At(recording, "drain", "done") ?? long.MaxValue),
            "v2 started before the drain finished"
        );
        Assert.That(At(recording, "hub v1", "gone"), Is.Not.Null, "hub v1 never stopped");
        CheckRuns(recording, drained ?? 0);
    }

    private static void CheckRuns(JsonObject recording, long drained)
    {
        var v2Starts = At(recording, "hub v2", "starting") ?? 0;
        var resumed = At(recording, "resume", "done") ?? long.MaxValue;
        var runs = (recording["runs"]?.AsArray() ?? [])
            .Select(r =>
                (
                    Started: r?["started"]?.GetValue<long>() ?? 0,
                    Ended: r?["ended"]?.GetValue<long>(),
                    By: r?["by"]?.GetValue<string>()
                )
            )
            .ToList();
        var waited = runs.Where(r => r.Started < drained && (r.Ended ?? long.MaxValue) > drained)
            .ToList();
        Assert.That(waited, Is.Not.Empty, "nothing was running when the drain started");
        Assert.That(
            runs.Where(r => r.Started < drained).Select(r => r.By),
            Has.All.EqualTo("worker v1"),
            "a run started before the drain ran somewhere else"
        );
        Assert.That(
            waited.Select(r => r.Ended ?? long.MaxValue),
            Has.All.LessThan(v2Starts),
            "v2 started while a run the drain waited for was still going"
        );
        Assert.That(
            runs.Where(r => r.Started > drained).Select(r => (r.By, r.Started >= resumed)),
            Has.All.EqualTo(("worker v2", true)),
            "work started during the drain, or on the old worker after it"
        );
        Assert.That(
            runs.Exists(r =>
                string.Equals(r.By, "worker v2", StringComparison.Ordinal) && r.Ended is not null
            ),
            "the new worker packed nothing"
        );
    }

    // When a step first printed a line starting with `start`.
    private static long? Said(JsonObject recording, string from, string start) =>
        recording["cli"]
            ?.AsArray()
            .FirstOrDefault(l =>
                string.Equals(l?["from"]?.GetValue<string>(), from, StringComparison.Ordinal)
                && (l?["text"]?.GetValue<string>() ?? "").StartsWith(
                    start,
                    StringComparison.Ordinal
                )
            )
            ?["t"]?.GetValue<long>();

    // When a process first reached `state`.
    private static long? At(JsonObject recording, string process, string state) =>
        recording["processes"]
            ?.AsArray()
            .FirstOrDefault(p =>
                string.Equals(p?["name"]?.GetValue<string>(), process, StringComparison.Ordinal)
            )
            ?["events"]?.AsArray()
            .FirstOrDefault(e =>
                string.Equals(e?["state"]?.GetValue<string>(), state, StringComparison.Ordinal)
            )
            ?["t"]?.GetValue<long>();
}
