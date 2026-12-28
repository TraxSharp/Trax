using System.Text.Json.Nodes;

namespace Trax.StateMachine;

/// <summary>
/// One more condition a transition needs beside its <see cref="TransitionDefinition{TState,TTrigger}.Guard"/>, with
/// the message a <c>GUARD_FAILED</c> refusal carries when it is the condition that fails. Declared by a second
/// <c>When(...).Because(...)</c> on the same transition.
/// </summary>
/// <param name="Guard">The condition, over (current context, trigger input).</param>
/// <param name="Message">What the refusal says when this condition fails and the guard before it held.</param>
public sealed record TransitionCheck(Func<JsonObject, JsonNode?, bool> Guard, string Message)
{
    /// <summary>
    /// <see cref="Guard"/> as it reads <see cref="Facts"/>, the time of the move; when set, the engine asks it in
    /// place of <see cref="Guard"/>.
    /// </summary>
    public Func<JsonObject, JsonNode?, Facts, bool>? GuardWithFacts { get; init; }
}
