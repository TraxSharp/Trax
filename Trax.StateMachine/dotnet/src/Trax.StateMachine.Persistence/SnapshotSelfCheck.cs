namespace Trax.StateMachine.Persistence;

/// <summary>
/// Runs every registered machine's differential self-check (<see cref="IMachine.SelfCheck"/>) and aggregates
/// the diffs. This is the runtime counterpart of the CI differential test: a host calls it at startup (from a
/// health check or a hosted service, injecting the discovered <see cref="IMachine"/>s) to prove the running C#
/// engine still reproduces each machine's committed corpus. Empty result == every machine agrees. A machine that
/// declares no differential and ships no corpus has nothing to replay; one that declares a differential and ships no
/// corpus is reported, since its self-check would otherwise pass without checking anything.
/// </summary>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/statemachine-api/runtime-integrity">SDK reference</seealso>
public static class SnapshotSelfCheck
{
    /// <summary>Self-check every machine; returns one diff per divergent case or missing corpus, machine-prefixed.</summary>
    public static IReadOnlyList<string> Run(IEnumerable<IMachine> machines)
    {
        var diffs = new List<string>();
        foreach (var machine in machines)
        {
            foreach (var diff in machine.SelfCheck())
                diffs.Add($"{machine.Name}: {diff}");
        }
        return diffs;
    }
}
