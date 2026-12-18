using System.Linq.Expressions;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Trax.StateMachine;

/// <summary>The root of the fluent configuration. See <see cref="MachineBuilder{TState,TTrigger}"/>.</summary>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/statemachine-api/machine#imachinebuilder">SDK reference</seealso>
public interface IMachineBuilder<TState, TTrigger>
    where TState : struct, Enum
    where TTrigger : struct, Enum
{
    /// <summary>
    /// The machine's stable id, written into every snapshot. Required. It must be kebab-case: lowercase letters
    /// and digits in hyphen-separated words, starting with a letter (<c>checkout</c>, <c>turnstile-two</c>),
    /// because it becomes a file name, a module name and a key segment in every generated artifact.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="id"/> is null or not kebab-case.</exception>
    IMachineBuilder<TState, TTrigger> Id(string id);

    /// <summary>The definition version (drives migration). Defaults to 1.</summary>
    IMachineBuilder<TState, TTrigger> Version(int version);

    /// <summary>The initial state and its fresh context. Required.</summary>
    IMachineBuilder<TState, TTrigger> StartsAt(TState state, Func<JsonObject> initialContext);

    /// <summary>Register a forward migration from <paramref name="fromVersion"/> to the next version.</summary>
    IMachineBuilder<TState, TTrigger> MigrateFrom(
        int fromVersion,
        Func<string, JsonObject, MigrationResult> migrate
    );

    /// <summary>
    /// Author the differential fuzzing inputs (test-only) the cross-language differential harness enumerates:
    /// representative per-trigger input samples, per-state seed contexts, and dense probe contexts. Declared
    /// here so the C# machine is the single source; the IR exporter carries them and the harness enumerates
    /// off the IR, with no hand-written machine.json. Only valid on a declaratively-authored machine (it rides
    /// the IR). Omit for machines with no cross-language differential.
    /// </summary>
    IMachineBuilder<TState, TTrigger> Differential(
        Action<IDifferentialBuilder<TState, TTrigger>> configure
    );

    /// <summary>
    /// The context of every state that declares none: a state without its own <c>Context</c> or <c>Holds</c> is
    /// built as if it called <see cref="IStateBuilder{TState,TTrigger}.Context{TContext}"/> with
    /// <typeparamref name="TContext"/>. A state that declares one keeps its own, and <c>Context()</c> declares an
    /// empty one.
    /// </summary>
    /// <typeparam name="TContext">The context record most states share.</typeparam>
    IMachineBuilder<TState, TTrigger> Context<TContext>() =>
        throw new NotSupportedException($"{GetType().Name} does not support a default context.");

    /// <summary>Begin configuring transitions and rules for a state.</summary>
    IStateBuilder<TState, TTrigger> In(TState state);

    /// <summary>
    /// Declare that the machine's instances belong to the system rather than to users. Only
    /// <c>IMachineInstances.Start</c> creates one, from a train or at startup; no user's draft operation (load,
    /// save, advance, send) reaches the machine, which answers them as an unknown machine. A train a system-owned
    /// machine invokes runs under Trax's trusted execution scope, so the host refuses one that declares
    /// <c>[TraxAuthorize]</c>. A machine without this is user-owned, and <c>Start</c> refuses it.
    /// </summary>
    IMachineBuilder<TState, TTrigger> SystemOwned() =>
        throw new NotSupportedException($"{GetType().Name} does not support SystemOwned.");

    /// <summary>
    /// The most live invoked runs one user may hold for entering one of this machine's invoking states to be allowed:
    /// the user's runs are counted across every machine, and entering when they already hold that many is refused
    /// with <c>INVOKE_LIMIT_REACHED</c>, and nothing is written. A run is live from the entry that queued it until it
    /// ends; a dispatched run whose state was left runs on to its next junction, and counts until then. Defaults to
    /// 10. The most one user can hold is the largest limit among the host's machines. System-owned instances are
    /// not capped here; the dispatcher's <c>MaxActiveJobs</c> bounds them.
    /// </summary>
    /// <param name="limit">The limit, at least 1.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="limit"/> is less than 1.</exception>
    IMachineBuilder<TState, TTrigger> InvokedRunLimit(int limit) =>
        throw new NotSupportedException($"{GetType().Name} does not support InvokedRunLimit.");

    /// <summary>
    /// Bind the C# handler for a <see cref="Rule.Custom"/> named <paramref name="name"/>, wherever the
    /// machine uses it (a transition's <c>When</c> or a state's <c>Requires</c>). A custom rule is the
    /// escape hatch for a predicate the declarative rules cannot express, hand-written once per runtime:
    /// this is the C# one, and the TypeScript twin's <c>customGuards</c> is the other. Build refuses a
    /// machine that names a custom rule with no handler bound.
    /// </summary>
    IMachineBuilder<TState, TTrigger> CustomGuard(
        string name,
        Func<JsonObject, JsonNode?, bool> guard
    ) =>
        throw new NotSupportedException(
            $"{GetType().Name} does not support custom guard handlers."
        );

    /// <summary>
    /// Bind the <see cref="IMachineLookup"/> type the host runs for the lookup <paramref name="name"/>, which a guard
    /// reads with <see cref="Rules.Lookup(string)"/>. The host resolves it from the request's services before each move
    /// whose rules read it. Build refuses a machine that reads a lookup with no type bound.
    /// </summary>
    IMachineBuilder<TState, TTrigger> Lookup(string name, Type lookupType) =>
        throw new NotSupportedException($"{GetType().Name} does not support lookups.");

    /// <summary>
    /// Declare the lookup <paramref name="name"/>, which a guard reads with <see cref="Rules.Lookup(string)"/>, as the
    /// typed delegate the host registers under that name (<c>AddStateMachines(o =&gt; o.Lookup(name, ...))</c>), given
    /// the values of the context fields <paramref name="from"/> names, in order. The host parses each into the
    /// delegate's parameter type and runs it as the instance's owner; a field that is null or does not parse fails
    /// every rule that reads the lookup. Build refuses a field the context of a state whose moves read it lacks.
    /// </summary>
    /// <typeparam name="TContext">The context record the fields are read from.</typeparam>
    /// <param name="name">The lookup's name.</param>
    /// <param name="from">The context fields the delegate is given, at least one.</param>
    IMachineBuilder<TState, TTrigger> LookupFrom<TContext>(
        string name,
        params Expression<Func<TContext, object?>>[] from
    ) => throw new NotSupportedException($"{GetType().Name} does not support lookups.");

    /// <summary>Bind <typeparamref name="TLookup"/> as the lookup <paramref name="name"/>.</summary>
    IMachineBuilder<TState, TTrigger> Lookup<TLookup>(string name)
        where TLookup : IMachineLookup => Lookup(name, typeof(TLookup));

    /// <summary>
    /// Bind the C# handler for a <see cref="Reduction.Custom"/> named <paramref name="name"/>: it receives
    /// the current context and the trigger input and returns the destination context. The TypeScript
    /// twin's <c>customReducers</c> is the other half. Build refuses a machine that names a custom
    /// reduction with no handler bound.
    /// </summary>
    IMachineBuilder<TState, TTrigger> CustomReducer(
        string name,
        Func<JsonObject, JsonNode?, JsonObject> reducer
    ) =>
        throw new NotSupportedException(
            $"{GetType().Name} does not support custom reducer handlers."
        );

    /// <summary>
    /// Declare the machine's <c>start</c>: the record a client starts an instance with, how it becomes the
    /// initial context, and who may start one. A machine a client can reach must declare its start's rule, or the
    /// host refuses to start; <c>Anonymous()</c> on a user-owned machine is refused the same way.
    /// <c>ISnapshotDraftService.Start</c> validates the input against the record's schema (never the context type),
    /// checks the start's rule, applies the reduction to the initial context and mints the instance's id. A host
    /// refuses to start when the reduction of a machine a client can reach copies the input into a field an invoked
    /// train's outcome, the effect or an event gated by <c>Requires</c> or <c>RequiresPolicy</c> writes.
    /// </summary>
    /// <typeparam name="TStartInput">The record a client starts an instance with; never the context type.</typeparam>
    /// <param name="configure">Declares the start's reduction and its rule.</param>
    IMachineBuilder<TState, TTrigger> Start<TStartInput>(
        Action<IStartBuilder<TStartInput>> configure
    ) => throw new NotSupportedException($"{GetType().Name} does not support Start.");

    /// <summary>
    /// Make <paramref name="state"/> decide <typeparamref name="TDecision"/>: entering it queues the library train
    /// that asks a decision (<c>Trax.StateMachine.Persistence.Decisions.IDecideTrain</c>) with the decision's key and
    /// the value of the one context field it judges, and nothing else of the context. The decider registered under
    /// the decision's key answers; the answer takes the outcome <paramref name="outcomes"/> declares for it, an answer
    /// below the bar takes <c>Unsure</c>, and a decision that fails (a decider that keeps throwing past its retries, an
    /// answer that is not an option, a guess the decision refuses) takes <c>Failed</c>. It is the same train, budget,
    /// retries and record as a decision a lexicon declares, and the state invokes nothing else.
    ///
    /// <para>The decision is an enum carrying <c>[Asks("...")]</c>, whose question key
    /// (<c>[Asks(Key = "...")]</c>, or the enum's name) is the decision's name; each member is an answer, with a
    /// <c>[Description]</c> the decider judges by. Only a machine derived from <c>Machine&lt;TState, TTrigger&gt;</c>
    /// declares one, and a host serves its decision when it registers the machine through the assembly scan of
    /// <c>AddStateMachines</c>, or as an <c>IMachine</c> it constructs itself before that call.</para>
    /// </summary>
    /// <typeparam name="TDecision">The decision: an enum with <c>[Asks]</c>, each member an answer with a <c>[Description]</c>.</typeparam>
    /// <param name="state">The state that decides.</param>
    /// <param name="outcomes">Declares the judged field and where each answer, an unsure answer, a failure and a cancel go.</param>
    /// <exception cref="ArgumentException">
    /// The decision has no <c>[Asks]</c>, a member has no <c>[Description]</c>, an answer has no outcome, or the judged
    /// field, <c>Failed</c>, <c>Cancelled</c> or (unless it refuses to guess) <c>Unsure</c> is missing or repeated; an
    /// outcome's <c>when</c> reads anything but the context; or a costly answer is taken on the decider's word alone.
    /// </exception>
    IMachineBuilder<TState, TTrigger> Decides<TDecision>(
        TState state,
        Action<IDecidesBuilder<TState, TDecision>> outcomes
    )
        where TDecision : struct, Enum =>
        throw new NotSupportedException($"{GetType().Name} does not support Decides.");

    /// <summary>
    /// Make <paramref name="state"/> decide a yes or no question, as <see cref="Decides{TDecision}"/> does a choice:
    /// the decider answers how likely yes is, and the answer is <see cref="YesNo.Yes"/> or <see cref="YesNo.No"/>, each
    /// with its outcome. The question is the <c>[Asks("...")]</c> on <typeparamref name="TQuestion"/>, whose
    /// <c>Yes</c> and <c>No</c> say what each answer means, and whose question key is the decision's name. The same
    /// decision a lexicon's <c>Decision: ... yes or no</c> declares.
    /// </summary>
    /// <typeparam name="TQuestion">A marker type carrying <c>[Asks]</c>, as for a train's <c>YesNo&lt;TQuestion&gt;</c>.</typeparam>
    /// <param name="state">The state that decides.</param>
    /// <param name="outcomes">Declares the judged field and where each answer, an unsure answer, a failure and a cancel go.</param>
    /// <exception cref="ArgumentException">As for <see cref="Decides{TDecision}"/>.</exception>
    IMachineBuilder<TState, TTrigger> DecidesYesNo<TQuestion>(
        TState state,
        Action<IDecidesBuilder<TState, YesNo>> outcomes
    ) => throw new NotSupportedException($"{GetType().Name} does not support DecidesYesNo.");

    /// <summary>
    /// Make <paramref name="state"/> score on the levels of <typeparamref name="TLevel"/>, as
    /// <see cref="Decides{TDecision}"/> does a choice: the decider places the judged value on the levels, lowest value
    /// first, and the level it rounds to takes its outcome. The levels are the enum's members, each with a
    /// <c>[Description]</c>; <c>[Asks("...")]</c> on the enum is the question. The same decision a lexicon's
    /// <c>Decision: ... on a scale</c> declares with its <c>Level:</c> lines.
    /// </summary>
    /// <typeparam name="TLevel">The levels: an enum with <c>[Asks]</c>, each member a level with a <c>[Description]</c>.</typeparam>
    /// <param name="state">The state that decides.</param>
    /// <param name="outcomes">Declares the judged field and where each level, an unsure answer, a failure and a cancel go.</param>
    /// <exception cref="ArgumentException">As for <see cref="Decides{TDecision}"/>.</exception>
    IMachineBuilder<TState, TTrigger> DecidesScore<TLevel>(
        TState state,
        Action<IDecidesBuilder<TState, TLevel>> outcomes
    )
        where TLevel : struct, Enum =>
        throw new NotSupportedException($"{GetType().Name} does not support DecidesScore.");

    /// <summary>
    /// Declare who may read an instance through <c>get</c>. A machine a client can reach must declare it, owner-only
    /// being the floor: <c>AnyAuthenticated()</c> or <c>Anonymous()</c> refuses startup, and <c>Requires</c> or
    /// <c>RequiresPolicy</c> narrow the owner's read further.
    /// </summary>
    /// <param name="rule">Declares the read's rule.</param>
    IMachineBuilder<TState, TTrigger> Get(Action<IReadRuleBuilder> rule) =>
        throw new NotSupportedException($"{GetType().Name} does not support Get.");

    /// <summary>
    /// Declare who may watch an instance through the push (<c>&lt;machine&gt;Changed</c>), under the same floor as
    /// <see cref="Get"/>.
    /// </summary>
    /// <param name="rule">Declares the subscription's rule.</param>
    IMachineBuilder<TState, TTrigger> Watch(Action<IReadRuleBuilder> rule) =>
        throw new NotSupportedException($"{GetType().Name} does not support Watch.");

    /// <summary>
    /// Declare who may delete an instance through <c>discard</c>, under the same floor as <see cref="Get"/>:
    /// owner-only, narrowed further by <c>Requires</c> or <c>RequiresPolicy</c>. A machine a client can reach must
    /// declare it. Whatever the rule, an instance in a committed state, an effect's target, a state that invokes a
    /// train, a state an invoked train's outcome reaches or the target of an event gated by a role or a policy is not
    /// discarded, nor is one an effect is running on (<c>DISCARD_NOT_ALLOWED</c>).
    /// </summary>
    /// <param name="rule">Declares the discard's rule.</param>
    IMachineBuilder<TState, TTrigger> Discard(Action<IReadRuleBuilder> rule) =>
        throw new NotSupportedException($"{GetType().Name} does not support Discard.");

    /// <summary>
    /// Let a caller in any of <paramref name="roles"/> read every owner's instances: open one through <c>get</c>,
    /// follow it through the push (<c>&lt;machine&gt;Changed</c>), and list them in a view. Owners keep reading their
    /// own under <see cref="Get"/> and <see cref="Watch"/>. It grants reading only: a move stays the owner's. Every such
    /// read is recorded (<c>trax.machine_read</c>: who read whose instance, how and when), and a store that cannot
    /// record one serves none. A machine that does not call it lets nobody read an instance they do not own.
    /// </summary>
    /// <param name="roles">The roles, at least one; a caller holding any of them reads every instance.</param>
    IMachineBuilder<TState, TTrigger> ReadBy(params string[] roles) =>
        throw new NotSupportedException($"{GetType().Name} does not support ReadBy.");

    /// <summary>
    /// Let a caller in any of <paramref name="roles"/> fire <paramref name="trigger"/> on every owner's instances, as
    /// staff accept a customer's return. Each role must also be granted <see cref="ReadBy"/>, and the trigger's own rule
    /// must admit the caller as it does for an owner. Every such move is recorded (<c>trax.machine_read</c>, via
    /// <c>move:&lt;trigger&gt;</c>) before it is made, and a store that cannot record one makes none. Every other
    /// trigger moves only the caller's own instance.
    /// </summary>
    /// <param name="trigger">The trigger the roles fire on any owner's instance.</param>
    /// <param name="roles">The roles, at least one, each also granted <see cref="ReadBy"/>.</param>
    IMachineBuilder<TState, TTrigger> MovedBy(TTrigger trigger, params string[] roles) =>
        throw new NotSupportedException($"{GetType().Name} does not support MovedBy.");
}
