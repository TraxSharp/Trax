---
title: Trax.StateMachine.Testing
description: "Reference for Trax.StateMachine.Testing: MachineConformance, CommittedMachines for machines derived from features, and DifferentialCorpus replay."
type: reference
area: testing
package: Trax.StateMachine.Testing
namespace: Trax.StateMachine.Testing
source:
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Testing/MachineConformance.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Testing/DifferentialCorpus.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Testing/CommittedMachines.cs
parent: Testing
grand_parent: SDK Reference
nav_order: 5
---

# Trax.StateMachine.Testing

Checks that keep a state machine, its committed artifacts and the TypeScript twin generated from them from drifting apart, and the machines an app derives from its features from drifting from the features. Each returns a list of human-readable problems, empty when everything agrees, for any test framework to assert on.

## Signatures

```csharp fragment
namespace Trax.StateMachine.Testing;

public static class MachineConformance
{
    public static IReadOnlyList<string> Check(IMachine machine, string irPath, string corpusPath);
    public static IReadOnlyList<string> CheckIr(IMachine machine, string irPath);
    public static IReadOnlyList<string> CheckCorpus(IMachine machine, string corpusPath);
    public static void WriteIr(IMachine machine, string irPath);
}

public static class CommittedMachines
{
    public static Task<IReadOnlyList<string>> CheckAsync(string features, string machines, IEnumerable<Assembly>? trainAssemblies = null, CancellationToken cancellationToken = default);
    public static Task AssertCurrentAsync(string features, string machines, IEnumerable<Assembly>? trainAssemblies = null, CancellationToken cancellationToken = default);
}

public static class DifferentialCorpus
{
    public static IReadOnlyList<string> Replay<TState, TTrigger>(SnapshotMachine<TState, TTrigger> machine, string goldenJson)
        where TState : struct, Enum
        where TTrigger : struct, Enum;
}
```

## Members

| Member | Description |
|--------|-------------|
| `CheckIr(machine, irPath)` | The committed `*.ir.json` at `irPath` equals `machine.ExportIr()`, trailing newlines aside. A missing file is reported. |
| `CheckCorpus(machine, corpusPath)` | The committed `differential.json` at `corpusPath` equals the corpus embedded in the machine's assembly (`machine.Corpus`). A machine with no embedded corpus passes when nothing is committed, and is reported when something is. |
| `Check(machine, irPath, corpusPath)` | `CheckIr`, `CheckCorpus`, and `machine.SelfCheck()`: the embedded corpus replays clean through this build's engine. Each self-check diff is reported as `self-check: the embedded corpus no longer replays: <diff>`. |
| `WriteIr(machine, irPath)` | Writes `machine.ExportIr()` to `irPath`, with a trailing newline |
| `CommittedMachines.CheckAsync(features, machines, trainAssemblies)` | The files `trax machine from-gherkin` writes to `machines` are what the `.feature` files and the lexicon in `features` derive today, as `trax machine from-gherkin --check` checks them: each machine's `.ir.json`, `host.json`, `access.txt` and `glossary.json`. Returns one line per file that is missing, stale, or an `.ir.json` no machine derives any more, each naming its path, or the derivation's problems when the features do not derive. Line endings are compared as LF. `trainAssemblies` are where the lexicon's trains are read from, as the host reads them. A directory with no lexicon throws `InvalidOperationException`, a lexicon with problems `FormatException`. |
| `CommittedMachines.AssertCurrentAsync(features, machines, trainAssemblies)` | `CheckAsync`, throwing an `InvalidOperationException` that lists every problem when there is one. |
| `DifferentialCorpus.Replay(machine, goldenJson)` | Replays a corpus produced by the `@traxsharp/state-machine` oracle through the C# engine and returns one diff per case it does not reproduce. Only reason codes and canonical wire are compared, not rejection detail. |

`IMachine` is in `Trax.StateMachine.Persistence`; see [State Machine API](/docs/sdk-reference/statemachine-api).

## Example

```csharp compile
using Trax.StateMachine.Persistence;
using Trax.StateMachine.Testing;

public static class ConformanceCheck
{
    public static void Run(IMachine machine, string irPath, string corpusPath)
    {
        var problems = MachineConformance.Check(machine, irPath, corpusPath);

        if (problems.Count > 0)
            throw new InvalidOperationException(string.Join("\n", problems));
    }
}
```

A test that holds an app's committed machines to its features:

```csharp fragment
[Test]
public Task The_committed_machines_are_what_the_features_derive() =>
    CommittedMachines.AssertCurrentAsync("features", "machines", [typeof(IIssueBoardingPassTrain).Assembly]);
```

## See also

- [State Machine API](/docs/sdk-reference/statemachine-api)
- [Testing](/docs/sdk-reference/testing)
