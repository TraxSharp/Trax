using Trax.StateMachine.Features;

namespace Trax.StateMachine.Persistence.Decisions;

/// <summary>
/// What <c>Decides&lt;TDecision&gt;</c> puts on a C# machine's state: the invoke of <see cref="IDecideTrain"/> with the
/// asking a state deciding in a lexicon is replayed with (<see cref="DecisionAsking.Of"/>), so both run one train, under
/// one budget, with one retry policy and one record.
/// </summary>
internal sealed class DecisionTrain : IDecisionTrain
{
    /// <summary>The one instance every <see cref="Machine{TState,TTrigger}"/> hands its builder.</summary>
    internal static readonly DecisionTrain Instance = new();

    private DecisionTrain() { }

    public IInvokeBuilder<TState, TTrigger> Invoke<TState, TTrigger>(
        IIrStateBuilder<TState, TTrigger> state,
        string stateName,
        Func<string> machine,
        DeclaredDecision decision
    )
        where TState : struct, Enum
        where TTrigger : struct, Enum =>
        state.InvokesAsOwner<IDecideTrain, DecisionAsking, DecisionChosen>(
            (context, _) => DecisionAsking.Of(machine(), stateName, decision, context)
        );
}
