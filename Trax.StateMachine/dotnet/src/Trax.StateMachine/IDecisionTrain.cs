using Trax.StateMachine.Features;

namespace Trax.StateMachine;

/// <summary>
/// Puts the library train that asks a decision on a state, for
/// <see cref="IMachineBuilder{TState,TTrigger}.Decides{TDecision}"/>. The train lives in
/// <c>Trax.StateMachine.Persistence</c>, whose <c>Machine&lt;TState, TTrigger&gt;</c> hands the builder its one
/// implementation, the same invoke a state that decides in a lexicon runs.
/// </summary>
internal interface IDecisionTrain
{
    /// <summary>
    /// Invokes the train on <paramref name="state"/>, named <paramref name="stateName"/>, asking <paramref name="decision"/> about the value of its judged
    /// field. <paramref name="machine"/> reads the machine's id when the state is entered.
    /// </summary>
    IInvokeBuilder<TState, TTrigger> Invoke<TState, TTrigger>(
        IIrStateBuilder<TState, TTrigger> state,
        string stateName,
        Func<string> machine,
        DeclaredDecision decision
    )
        where TState : struct, Enum
        where TTrigger : struct, Enum;
}
