using System.Linq.Expressions;

namespace Trax.StateMachine;

/// <summary>
/// Declares what a state that decides judges and where each answer goes. Handed to the callback of
/// <see cref="IMachineBuilder{TState,TTrigger}.Decides{TDecision}"/>,
/// <see cref="IMachineBuilder{TState,TTrigger}.DecidesYesNo{TQuestion}"/> and
/// <see cref="IMachineBuilder{TState,TTrigger}.DecidesScore{TLevel}"/>.
///
/// <para>Every member of <typeparamref name="TDecision"/> needs an <c>On</c>; <see cref="Unsure"/> is required
/// unless the decision <see cref="RefusesToGuess"/>, and refused when it does; <see cref="About{TContext,TField}"/>,
/// <see cref="Failed"/> and <see cref="Cancelled"/> are required, each once. The outcomes are tried in the order
/// declared, and the first that holds is taken, as a lexicon's <c>Outcome:</c> lines are.</para>
/// </summary>
/// <typeparam name="TState">The machine's state enum.</typeparam>
/// <typeparam name="TDecision">
/// The answers: the choice's enum, carrying <c>[Asks]</c>, each member an answer with a <c>[Description]</c>; a score's
/// levels; or <see cref="YesNo"/>.
/// </typeparam>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/statemachine-api/machine#idecidesbuilder">SDK reference</seealso>
public interface IDecidesBuilder<TState, TDecision>
    where TState : struct, Enum
    where TDecision : struct, Enum
{
    /// <summary>
    /// The one context field the decision judges, e.g. <c>(TicketContext c) =&gt; c.Message</c>. The decider is given
    /// its value alone (a string as its text, anything else as its JSON), never the rest of the context. A selector
    /// that reaches past the top level (<c>c =&gt; c.Order.Note</c>) throws <see cref="ArgumentException"/>.
    /// </summary>
    IDecidesBuilder<TState, TDecision> About<TContext, TField>(
        Expression<Func<TContext, TField>> field
    );

    /// <summary>
    /// When the decider answers <paramref name="answer"/>, and <paramref name="when"/> holds, go to
    /// <paramref name="target"/>. Declare several for one answer to route it on the context: the first that holds is
    /// taken, so one with no <paramref name="when"/> after the others is the fallback.
    /// </summary>
    /// <param name="answer">A member of <typeparamref name="TDecision"/>.</param>
    /// <param name="target">The state the machine enters.</param>
    /// <param name="when">
    /// A rule over the context the outcome also needs, e.g. <c>Rules.Field((Ctx c) =&gt; c.Total).AtMost(200)</c>, as
    /// a lexicon's <c>Outcome: "..." when Refund and context total is at most 200</c>. It reads the context only: the
    /// answer is read by its option. <see langword="null"/> takes the outcome on the answer alone.
    /// </param>
    /// <param name="reduce">How the answer (<c>choice</c>, <c>confidence</c>) becomes the target's context; <see langword="null"/> keeps it.</param>
    IDecidesBuilder<TState, TDecision> On(
        TDecision answer,
        TState target,
        Rule? when = null,
        Reduction? reduce = null
    );

    /// <summary>
    /// When the decider answers any of <paramref name="answers"/>, go to <paramref name="target"/>: one outcome for
    /// several answers, as a lexicon's <c>Outcome: "..." when Low or Normal</c>. It has no <c>when</c> of its own, as
    /// the lexicon's has none: give each answer its own <see cref="On(TDecision, TState, Rule?, Reduction?)"/> to route
    /// it on the context. Write the answers as a collection, e.g. <c>On([Size.Few, Size.Some], State.Small)</c>.
    /// </summary>
    /// <param name="answers">Members of <typeparamref name="TDecision"/>, at least one, each once.</param>
    /// <param name="target">The state the machine enters.</param>
    /// <param name="reduce">How the answer (<c>choice</c>, <c>confidence</c>) becomes the target's context; <see langword="null"/> keeps it.</param>
    IDecidesBuilder<TState, TDecision> On(
        IReadOnlyList<TDecision> answers,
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

    /// <summary>
    /// The confidence, from 0 to 1, below which <paramref name="answer"/> is unsure, in place of the decision's
    /// <see cref="AtLeast(double)"/>: a lexicon's <c>Option: Refund "..." at 0.7</c>.
    /// </summary>
    IDecidesBuilder<TState, TDecision> AtLeast(TDecision answer, double confidence);

    /// <summary>
    /// Marks <paramref name="answer"/> costly, as a lexicon's <c>costly</c> does: it is taken only where the context
    /// agrees. The first <c>On</c> that takes it has a <c>when</c> that reads a context field other than the
    /// judged one, or a custom rule, and a later one takes it where that rule fails, with no <c>when</c> or the
    /// opposite one; a confident answer alone never reaches the costly state.
    /// </summary>
    IDecidesBuilder<TState, TDecision> Costly(TDecision answer);

    /// <summary>
    /// The floor, from 0 to 1, on the decision's recorded accuracy: a lexicon's <c>Eval: at least 0.9</c>. It does not
    /// change what the running machine takes: it is part of the decision the host serves, so a lexicon that declares
    /// the same decision states the same floor, and there <c>trax machine eval --check</c> and
    /// <c>trax machine from-gherkin --check</c> hold the decision's recorded answers to it. None by default.
    /// </summary>
    IDecidesBuilder<TState, TDecision> EvalAtLeast(double accuracy);

    /// <summary>An answer below the bar fails the decision rather than being taken as unsure.</summary>
    IDecidesBuilder<TState, TDecision> RefusesToGuess();
}
