namespace Trax.StateMachine.Persistence;

/// <summary>
/// The state each registered machine starts in, by name (see <see cref="EfSnapshotStore.InitialStates"/>). Null for a
/// name no registered machine has.
/// </summary>
internal sealed class MachineInitialStates(IEnumerable<IMachine> machines)
{
    private readonly Lazy<IReadOnlyDictionary<string, string>> _byName = new(() =>
        machines
            .OfType<IMachineInternals>()
            .GroupBy(m => ((IMachine)m).Name, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().InitialState, StringComparer.Ordinal)
    );

    /// <summary>The initial state of the machine named <paramref name="machine"/>, or null.</summary>
    public string? Of(string machine) => _byName.Value.GetValueOrDefault(machine);
}
