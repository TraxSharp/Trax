using System.Linq.Expressions;

namespace Trax.StateMachine;

/// <summary>
/// Says which context fields a state's invoked train takes. Returned by
/// <see cref="IStateBuilder{TState,TTrigger}.Invokes{TTrain}"/>.
/// </summary>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/statemachine-api/machine#iinvokeinputbuilder">SDK reference</seealso>
public interface IInvokeInputBuilder<TState, TTrigger>
    where TState : struct, Enum
    where TTrigger : struct, Enum
{
    /// <summary>
    /// The train's input is these context fields, each given to the input field of the same name:
    /// <c>.Takes((CheckoutContext c) =&gt; c.Lines, c =&gt; c.PaymentToken)</c>. A value is converted through its
    /// JSON, so a list of one record fills a list of another with the same fields.
    /// <see cref="MachineBuilder{TState,TTrigger}.Build"/> refuses a field the state's context does not have, one the
    /// input does not have or types differently, and an input field that may not be null and is not named.
    /// </summary>
    /// <typeparam name="TContext">The state's context record.</typeparam>
    /// <param name="fields">The context fields the train takes, each by its member.</param>
    /// <exception cref="ArgumentException">A selector is not a single field, or a field is named twice.</exception>
    IInvokeBuilder<TState, TTrigger> Takes<TContext>(
        params Expression<Func<TContext, object?>>[] fields
    );
}
