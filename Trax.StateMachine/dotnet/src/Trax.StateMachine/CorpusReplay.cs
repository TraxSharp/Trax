using System.ComponentModel;
using System.Text.Json.Nodes;
using Trax.Core.Extensions;

namespace Trax.StateMachine;

/// <summary>
/// Replays a shared, TypeScript-generated differential corpus (produced by the <c>@traxsharp/state-machine</c>
/// oracle) through the C# engine and returns one human-readable diff per case the machine does NOT reproduce
/// (an empty list means exact agreement). TypeScript enumerates the reachable behaviour space and records
/// each outcome as canonical wire (on a transition) or a rejection code; this reproduces every case. Only
/// reason codes and canonical wire are compared, never rejection detail.
///
/// <para>The corpus is format 2 (<c>conformance/PROTOCOL.md</c>): a <c>givens</c> table, one case per line naming a
/// given by key, and <c>noTransition</c>, the triggers a state has no edge for, each replayed once from every given in
/// that state with no input. A corpus of any other format is refused with a single diff, so it never passes.</para>
///
/// <para>This lives in the core engine (not the test-only package) so a running host can replay a committed
/// corpus at startup as a self-check, the same proof the differential test runs in CI.</para>
/// </summary>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/statemachine-api/machine-conformance">SDK reference</seealso>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class CorpusReplay
{
    /// <summary>The corpus format this engine reads; any other is refused.</summary>
    internal const int Format = 2;

    /// <summary>Replay a committed golden through <paramref name="machine"/>; empty result == exact agreement.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static IReadOnlyList<string> Replay<TState, TTrigger>(
        SnapshotMachine<TState, TTrigger> machine,
        string goldenJson
    )
        where TState : struct, Enum
        where TTrigger : struct, Enum
    {
        var doc = (JsonObject)JsonNode.Parse(goldenJson).NotNull();
        var format = doc["format"];
        if (format is not JsonValue v || !v.TryGetValue<int>(out var n) || n != Format)
            return
            [
                $"the corpus is format {format?.ToJsonString() ?? "null"}; this engine reads format "
                    + $"{Format} only. Regenerate it.",
            ];

        var machineId = doc["machine"].NotNull().GetValue<string>();
        var version = doc["version"].NotNull().GetValue<int>();
        var givens = (JsonObject)doc["givens"].NotNull();
        var noTransition = (JsonObject)doc["noTransition"].NotNull();

        Snapshot Given(string key) =>
            givens[key] is JsonObject g
                ? new Snapshot
                {
                    Machine = machineId,
                    Version = version,
                    State = g["state"].NotNull().GetValue<string>(),
                    Context = (JsonObject)g["context"].NotNull().DeepClone(),
                }
                : throw new InvalidDataException(
                    $"The corpus names a given it does not hold: {key}."
                );

        var diffs = new List<string>();
        foreach (var node in (JsonArray)doc["cases"].NotNull())
        {
            var c = (JsonObject)node.NotNull();
            var wire = c["wire"]?.GetValue<string>();
            var reason = c["reason"]?.GetValue<string>();
            if ((wire is null) == (reason is null))
                throw new InvalidDataException(
                    $"A corpus case carries both or neither of wire and reason: {c.ToJsonString()}."
                );
            var given = Given(c["given"].NotNull().GetValue<string>());
            var trigger = c["trigger"].NotNull().GetValue<string>();
            Check(machine, given, trigger, c["input"]?.DeepClone(), wire, reason, diffs);
        }

        ReplayFolded(machine, givens, noTransition, Given, diffs);
        return diffs;
    }

    // A folded pair answers NO_TRANSITION from every given in its state, fired with no input.
    private static void ReplayFolded<TState, TTrigger>(
        SnapshotMachine<TState, TTrigger> machine,
        JsonObject givens,
        JsonObject noTransition,
        Func<string, Snapshot> given,
        List<string> diffs
    )
        where TState : struct, Enum
        where TTrigger : struct, Enum
    {
        foreach (var (key, node) in givens)
        {
            var state = node.NotNull()["state"].NotNull().GetValue<string>();
            if (noTransition[state] is not JsonArray triggers)
                continue;
            foreach (var trigger in triggers)
                Check(
                    machine,
                    given(key),
                    trigger.NotNull().GetValue<string>(),
                    input: null,
                    wantWire: null,
                    wantReason: RefusalCode.NoTransition.ToWire(),
                    diffs
                );
        }
    }

    // Each trigger kind replays through the entry point that owns it, as the twin enumerates it: an invoked train's
    // outcome (Fetching.done) through the outcome path, a state's timer (Review.after) through AdvanceTimer. Advance
    // refuses both.
    private static void Check<TState, TTrigger>(
        SnapshotMachine<TState, TTrigger> machine,
        Snapshot snap,
        string trigger,
        JsonNode? input,
        string? wantWire,
        string? wantReason,
        List<string> diffs
    )
        where TState : struct, Enum
        where TTrigger : struct, Enum
    {
        var result =
            machine.IsOutcomeTrigger(trigger) ? machine.AdvanceOutcome(snap, trigger, input)
            : machine.IsTimerTrigger(trigger) ? machine.AdvanceTimer(snap, trigger)
            : machine.Advance(snap, trigger, input);
        var (outcome, wire, reason) = result switch
        {
            AdvanceResult.Transitioned t => (
                "transitioned",
                machine.Serialize(t.Snapshot),
                (string?)null
            ),
            AdvanceResult.Rejected r => ("rejected", (string?)null, r.Reason.ToWire()),
            _ => ("internal-error", null, null),
        };
        var wantOutcome = wantWire is null ? "rejected" : "transitioned";

        if (
            !string.Equals(outcome, wantOutcome, StringComparison.Ordinal)
            || !string.Equals(wire, wantWire, StringComparison.Ordinal)
            || !string.Equals(reason, wantReason, StringComparison.Ordinal)
        )
        {
            var payload = input is null ? "" : " " + input.ToJsonString();
            diffs.Add(
                $"[{snap.State} + {trigger}{payload}] oracle {wantOutcome} "
                    + $"{wantWire ?? wantReason}, C# {outcome} {wire ?? reason}"
            );
        }
    }
}
