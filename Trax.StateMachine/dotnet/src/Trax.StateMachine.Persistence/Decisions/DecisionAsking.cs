namespace Trax.StateMachine.Persistence.Decisions;

/// <summary>
/// The input of <see cref="IDecideTrain"/>: which decision to ask, and the value it is asked about. The server builds
/// it when the deciding state is entered, from the host file and the instance's context; no client writes it.
/// </summary>
/// <param name="Machine">The machine whose state decides.</param>
/// <param name="State">The state that decides.</param>
/// <param name="Decision">The decision's name, as the lexicon declares it.</param>
/// <param name="About">
/// The value of the one context field the decision judges (its <c>About:</c>): the text of a string, the JSON of
/// anything else, or null when the field holds nothing. Nothing else of the context is carried.
/// </param>
public sealed record DecisionAsking(string Machine, string State, string Decision, string? About);
