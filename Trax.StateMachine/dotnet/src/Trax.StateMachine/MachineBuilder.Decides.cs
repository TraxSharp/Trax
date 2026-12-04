using System.ComponentModel;
using System.Linq.Expressions;
using System.Reflection;
using Trax.Core.Decisions;
using Trax.StateMachine.Features;

namespace Trax.StateMachine;

/// <summary>
/// <see cref="IMachineBuilder{TState,TTrigger}.Decides{TDecision}"/>: a state that decides, written in C#, compiled to
/// the same invoke of the library decide train, with the same outcome rules on its answer, that a state deciding in a
/// lexicon is replayed into.
/// </summary>
public sealed partial class MachineBuilder<TState, TTrigger>
{
    private readonly Dictionary<TState, DeclaredDecision> _decisions = [];

    /// <summary>
    /// Puts the library decide train on a state for <see cref="Decides{TDecision}"/>. A machine derived from
    /// <c>Machine&lt;TState, TTrigger&gt;</c> in <c>Trax.StateMachine.Persistence</c> sets it; a bare builder has none,
    /// and refuses <c>Decides</c>.
    /// </summary>
    internal IDecisionTrain? DecisionTrain { get; init; }

    /// <summary>The decision each deciding state makes, by state.</summary>
    internal IReadOnlyDictionary<TState, DeclaredDecision> Decisions => _decisions;

    /// <inheritdoc/>
    public IMachineBuilder<TState, TTrigger> Decides<TDecision>(
        TState state,
        Action<IDecidesBuilder<TState, TDecision>> outcomes
    )
        where TDecision : struct, Enum
    {
        ArgumentNullException.ThrowIfNull(outcomes);
        if (DecisionTrain is not { } train)
            throw new NotSupportedException(
                "Decides runs the decide train of Trax.StateMachine.Persistence, so it is declared in the Configure "
                    + "of a machine derived from Machine<TState, TTrigger>, not on a bare MachineBuilder."
            );
        if (_decisions.ContainsKey(state))
            throw new ArgumentException(
                $"The state {state} already decides; a state makes one decision.",
                nameof(state)
            );

        var builder = new DecidesBuilder<TDecision>();
        outcomes(builder);
        var decision = builder.Declare(state);

        var invoke = train.Invoke(
            (IIrStateBuilder<TState, TTrigger>)In(state),
            state.ToString(),
            () => _id ?? "",
            decision
        );
        builder.Route(invoke);
        _decisions[state] = decision;
        return this;
    }

    // Collects one Decides, and checks it as the lexicon checks a state that decides.
    private sealed class DecidesBuilder<TDecision> : IDecidesBuilder<TState, TDecision>
        where TDecision : struct, Enum
    {
        private readonly List<(TDecision Answer, TState Target, Reduction? Reduce)> _answers = [];
        private readonly List<(TState Target, Reduction? Reduce)> _unsure = [];
        private readonly List<(TState Target, Reduction? Reduce)> _failed = [];
        private readonly List<(TState Target, Reduction? Reduce)> _cancelled = [];
        private string? _about;
        private string _decider = DeclaredDecision.DefaultDecider;
        private double? _atLeast;
        private bool _refusesToGuess;

        public IDecidesBuilder<TState, TDecision> About<TContext, TField>(
            Expression<Func<TContext, TField>> field
        )
        {
            ArgumentNullException.ThrowIfNull(field);
            _about = MemberPath.Of(field);
            return this;
        }

        public IDecidesBuilder<TState, TDecision> On(
            TDecision answer,
            TState target,
            Reduction? reduce = null
        )
        {
            _answers.Add((answer, target, reduce));
            return this;
        }

        public IDecidesBuilder<TState, TDecision> Unsure(TState target, Reduction? reduce = null)
        {
            _unsure.Add((target, reduce));
            return this;
        }

        public IDecidesBuilder<TState, TDecision> Failed(TState target, Reduction? reduce = null)
        {
            _failed.Add((target, reduce));
            return this;
        }

        public IDecidesBuilder<TState, TDecision> Cancelled(TState target, Reduction? reduce = null)
        {
            _cancelled.Add((target, reduce));
            return this;
        }

        public IDecidesBuilder<TState, TDecision> DecidedBy(string key)
        {
            ArgumentNullException.ThrowIfNull(key);
            if (!QuestionKey.IsValid(key))
                throw new ArgumentException(
                    $"The decider key '{key}' is not 1 to {QuestionKey.MaxLength} ASCII letters, digits, '_', '-' "
                        + "or '.'.",
                    nameof(key)
                );
            _decider = key;
            return this;
        }

        public IDecidesBuilder<TState, TDecision> AtLeast(double confidence)
        {
            if (double.IsNaN(confidence) || confidence is < 0 or > 1)
                throw new ArgumentOutOfRangeException(
                    nameof(confidence),
                    confidence,
                    "A confidence is from 0 to 1."
                );
            _atLeast = confidence;
            return this;
        }

        public IDecidesBuilder<TState, TDecision> RefusesToGuess()
        {
            _refusesToGuess = true;
            return this;
        }

        // The decision as the host file would carry it, from the enum's [Asks] and its members' [Description]s.
        public DeclaredDecision Declare(TState state)
        {
            var type = typeof(TDecision);
            var problems = new List<string>();
            var asks = type.GetCustomAttribute<AsksAttribute>(inherit: false);
            var name = QuestionKey.For(type);
            if (asks is null)
                problems.Add($"{type.Name} has no [Asks(\"...\")] saying what is asked.");
            else if (DeclaredDecision.HasUrl(asks.Question))
                problems.Add($"the question of {type.Name} holds a URL.");
            if (!QuestionKey.IsValid(name))
                problems.Add(
                    $"{type.Name} is asked under the key '{name}', which is not 1 to {QuestionKey.MaxLength} ASCII "
                        + "letters, digits, '_', '-' or '.'. Set one with [Asks(..., Key = \"...\")]."
                );

            var options = OptionsOf(type, problems);
            OutcomeProblems(problems);

            if (problems.Count > 0)
                throw new ArgumentException(
                    $"The state {state} cannot decide {type.Name}: {string.Join(' ', problems)}",
                    nameof(state)
                );

            return new DeclaredDecision(
                name,
                asks?.Question ?? "",
                DeclaredDecision.ChoiceKind,
                _about ?? "",
                options,
                _atLeast,
                _refusesToGuess,
                EvalAtLeast: null,
                _decider
            );
        }

        // Each member of the enum an answer, in declaration order, with the description the decider judges by.
        private List<DeclaredOption> OptionsOf(Type type, List<string> problems)
        {
            var members = Enum.GetValues<TDecision>().Distinct().ToList();
            var options = new List<DeclaredOption>();
            foreach (var member in members)
            {
                var description = type.GetField(
                        member.ToString(),
                        BindingFlags.Public | BindingFlags.Static
                    )
                    ?.GetCustomAttribute<DescriptionAttribute>()
                    ?.Description;
                if (string.IsNullOrWhiteSpace(description))
                    problems.Add(
                        $"{type.Name}.{member} has no [Description]: the decider judges by it, not by the name."
                    );
                else if (DeclaredDecision.HasUrl(description))
                    problems.Add($"the description of {type.Name}.{member} holds a URL.");
                if (
                    !_answers.Exists(a =>
                        EqualityComparer<TDecision>.Default.Equals(a.Answer, member)
                    )
                )
                    problems.Add(
                        $"there is no On({type.Name}.{member}, ...). Every answer has one."
                    );
                options.Add(
                    new DeclaredOption(member.ToString(), description, AtLeast: null, Costly: false)
                );
            }
            if (members.Count < 2)
                problems.Add($"{type.Name} has fewer than two answers.");
            foreach (var answer in _answers)
                if (!Enum.IsDefined(answer.Answer))
                    problems.Add($"On({answer.Answer}) is not a member of {type.Name}.");

            return options;
        }

        // Where the answers go: the judged field, every answer, an unsure answer unless it refuses to guess, a failure
        // and a cancel, each once.
        private void OutcomeProblems(List<string> problems)
        {
            if (_about is null)
                problems.Add("there is no About(...) naming the context field it judges.");
            else if (_about.Contains('.', StringComparison.Ordinal))
                problems.Add(
                    $"About(...) names '{_about}', which is not a top-level field of the context."
                );
            if (_refusesToGuess && _unsure.Count > 0)
                problems.Add(
                    "it refuses to guess, so it has no Unsure(...): an unsure answer fails."
                );
            if (!_refusesToGuess && _unsure.Count != 1)
                problems.Add(
                    _unsure.Count == 0
                        ? "there is no Unsure(...). Declare one, or RefusesToGuess()."
                        : "Unsure(...) is declared more than once."
                );
            if (_failed.Count != 1)
                problems.Add(
                    _failed.Count == 0
                        ? "there is no Failed(...)."
                        : "Failed(...) is declared more than once."
                );
            if (_cancelled.Count != 1)
                problems.Add(
                    _cancelled.Count == 0
                        ? "there is no Cancelled(...)."
                        : "Cancelled(...) is declared more than once."
                );
        }

        // Each answer done on its option, unsure done on no answer, as a lexicon's outcomes are composed.
        public void Route(IInvokeBuilder<TState, TTrigger> invoke)
        {
            foreach (var (answer, target, reduce) in _answers)
                invoke.OnDone(
                    target,
                    new Rule.OneOf(RuleSource.Input, DeclaredDecision.Choice, [answer.ToString()]),
                    reduce
                );
            foreach (var (target, reduce) in _unsure)
                invoke.OnDone(
                    target,
                    new Rule.Absent(RuleSource.Input, DeclaredDecision.Choice),
                    reduce
                );
            invoke.OnFailed(_failed[0].Target, _failed[0].Reduce);
            invoke.OnCancelled(_cancelled[0].Target, _cancelled[0].Reduce);
        }
    }
}
