using System.Linq.Expressions;

namespace Trax.StateMachine;

/// <summary>
/// Declares what a state that decides judges and where each answer goes. Handed to the callback of
/// <see cref="IMachineBuilder{TState,TTrigger}.Decides{TDecision}"/>.
///
/// <para>Every member of <typeparamref name="TDecision"/> needs an <see cref="On"/>; <see cref="Unsure"/> is required
/// unless the decision <see cref="RefusesToGuess"/>, and refused when it does; <see cref="About{TContext,TField}"/>,
/// <see cref="Failed"/> and <see cref="Cancelled"/> are required, each once.</para>
/// </summary>
/// <typeparam name="TState">The machine's state enum.</typeparam>
/// <typeparam name="TDecision">The decision: an enum carrying <c>[Asks]</c>, each member an answer with a <c>[Description]</c>.</typeparam>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/statemachine-api/machine#idecidesbuilder">SDK reference</seealso>
public interface IDecidesBuilder<TState, TDecision>
    where TState : struct, Enum
    where TDecision : struct, Enum
{
    /// <summary>
    /// The one context field the decision judges, e.g. <c>(TicketContext c) =&gt; c.Message</c>. The decider is given
    /// its value alone (a string as its text, anything else as its JSON), never the rest of the context.
    /// </summary>
    IDecidesBuilder<TState, TDecision> About<TContext, TField>(
        Expression<Func<TContext, TField>> field
    );

    /// <summary>When the decider answers <paramref name="answer"/>, go to <paramref name="target"/>.</summary>
    /// <param name="answer">A member of <typeparamref name="TDecision"/>.</param>
    /// <param name="target">The state the machine enters.</param>
    /// <param name="reduce">How the answer (<c>choice</c>, <c>confidence</c>) becomes the target's context; <see langword="null"/> keeps it.</param>
    IDecidesBuilder<TState, TDecision> On(
        TDecision answer,
        TState target,
        Reduction? reduce = null
    );

    /// <summary>When the decider's confidence is below the bar, go to <paramref name="target"/>.</summary>
    IDecidesBuilder<TState, TDecision> Unsure(TState target, Reduction? reduce = null);

    /// <summary>
    /// When the decision fails, go to <paramref name="target"/>: a decider that keeps throwing past its retries, an
    /// answer that is not an option, or an unsure answer to a decision that refuses to guess.
    /// </summary>
    IDecidesBuilder<TState, TDecision> Failed(TState target, Reduction? reduce = null);

    /// <summary>When the asking is cancelled (a timeout, or an operator's cancel), go to <paramref name="target"/>.</summary>
    IDecidesBuilder<TState, TDecision> Cancelled(TState target, Reduction? reduce = null);

    /// <summary>
    /// The key of the <c>IDecider</c> that answers, registered with <c>AddKeyedSingleton&lt;IDecider, T&gt;(key)</c>.
    /// Defaults to the key <c>"default"</c>.
    /// </summary>
    IDecidesBuilder<TState, TDecision> DecidedBy(string key);

    /// <summary>The confidence, from 0 to 1, below which an answer is unsure. Defaults to 0.</summary>
    IDecidesBuilder<TState, TDecision> AtLeast(double confidence);

    /// <summary>An answer below the bar fails the decision rather than being taken as unsure.</summary>
    IDecidesBuilder<TState, TDecision> RefusesToGuess();
}
