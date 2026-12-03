namespace Trax.StateMachine.Gherkin.Reqnroll;

/// <summary>
/// One asking of a decision in a scenario run against a host: the decision, where the scenario is, how many times the
/// instance has been asked it in this scenario, the judged value, and the outcome the scenario's When names, with the
/// answer that outcome takes. An <see cref="IFeatureAnswers"/> answers it.
/// </summary>
/// <param name="Decision">The decision's name, as the lexicon declares it.</param>
/// <param name="Feature">The feature's title.</param>
/// <param name="Scenario">The scenario's title.</param>
/// <param name="Occurrence">Which asking of the decision on this instance in this scenario it is, from 1.</param>
/// <param name="About">The judged context field's value, as the decider is given it: a string's text, anything else's JSON.</param>
/// <param name="Outcome">The phrase of the outcome the When names (<c>the ticket goes to refunds</c>).</param>
/// <param name="Failed">Whether that outcome is the decision's failed one.</param>
/// <param name="Choice">
/// The answer the outcome takes (an option, <c>Yes</c> or <c>No</c>, or a level), or null when it is the unsure one or
/// the failed one.
/// </param>
public sealed record FeatureAsking(
    string Decision,
    string Feature,
    string Scenario,
    int Occurrence,
    string? About,
    string Outcome,
    bool Failed,
    string? Choice
);
