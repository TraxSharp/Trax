using System.ComponentModel;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json.Nodes;
using Trax.Core.Decisions;
using Trax.StateMachine.Features;

namespace Trax.StateMachine;

/// <summary>
/// <see cref="IMachineBuilder{TState,TTrigger}.Decides{TDecision}"/>,
/// <see cref="IMachineBuilder{TState,TTrigger}.DecidesYesNo{TQuestion}"/> and
/// <see cref="IMachineBuilder{TState,TTrigger}.DecidesScore{TLevel}"/>: a state that decides, written in C#, compiled
/// to the same invoke of the library decide train, with the same outcome rules on its answer, that a state deciding in
/// a lexicon is replayed into.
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
        where TDecision : struct, Enum =>
        Decide(
            state,
            outcomes,
            new DecidesBuilder<TDecision>(DeclaredDecision.ChoiceKind, typeof(TDecision))
        );

    /// <inheritdoc/>
    public IMachineBuilder<TState, TTrigger> DecidesYesNo<TQuestion>(
        TState state,
        Action<IDecidesBuilder<TState, YesNo>> outcomes
    ) =>
        Decide(
            state,
            outcomes,
            new DecidesBuilder<YesNo>(DeclaredDecision.YesNoKind, typeof(TQuestion))
        );

    /// <inheritdoc/>
    public IMachineBuilder<TState, TTrigger> DecidesScore<TLevel>(
        TState state,
        Action<IDecidesBuilder<TState, TLevel>> outcomes
    )
        where TLevel : struct, Enum =>
        Decide(
            state,
            outcomes,
            new DecidesBuilder<TLevel>(DeclaredDecision.ScoreKind, typeof(TLevel))
        );

    private MachineBuilder<TState, TTrigger> Decide<TAnswer>(
        TState state,
        Action<IDecidesBuilder<TState, TAnswer>> outcomes,
        DecidesBuilder<TAnswer> builder
    )
        where TAnswer : struct, Enum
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

    // Collects one decision, and checks it as the lexicon checks a state that decides. TAnswer is the choice's enum, the
    // score's levels, or YesNo; Asked is the type whose [Asks] holds the question.
    private sealed class DecidesBuilder<TAnswer>(string kind, Type asked)
        : IDecidesBuilder<TState, TAnswer>
        where TAnswer : struct, Enum
    {
        private readonly List<(
            TAnswer Answer,
            TState Target,
            Rule? When,
            Reduction? Reduce
        )> _answers = [];
        private readonly Dictionary<TAnswer, double> _bars = [];
        private readonly HashSet<TAnswer> _costly = [];
        private readonly List<(TState Target, Reduction? Reduce)> _unsure = [];
        private readonly List<(TState Target, Reduction? Reduce)> _failed = [];
        private readonly List<(TState Target, Reduction? Reduce)> _cancelled = [];
        private string? _about;
        private string _decider = DeclaredDecision.DefaultDecider;
        private double? _atLeast;
        private bool _refusesToGuess;

        private static string Answers => typeof(TAnswer).Name;

        public IDecidesBuilder<TState, TAnswer> About<TContext, TField>(
            Expression<Func<TContext, TField>> field
        )
        {
            ArgumentNullException.ThrowIfNull(field);
            _about = MemberPath.Of(field);
            return this;
        }

        public IDecidesBuilder<TState, TAnswer> On(
            TAnswer answer,
            TState target,
            Rule? when = null,
            Reduction? reduce = null
        )
        {
            _answers.Add((answer, target, when, reduce));
            return this;
        }

        public IDecidesBuilder<TState, TAnswer> Unsure(TState target, Reduction? reduce = null)
        {
            _unsure.Add((target, reduce));
            return this;
        }

        public IDecidesBuilder<TState, TAnswer> Failed(TState target, Reduction? reduce = null)
        {
            _failed.Add((target, reduce));
            return this;
        }

        public IDecidesBuilder<TState, TAnswer> Cancelled(TState target, Reduction? reduce = null)
        {
            _cancelled.Add((target, reduce));
            return this;
        }

        public IDecidesBuilder<TState, TAnswer> DecidedBy(string key)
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

        public IDecidesBuilder<TState, TAnswer> AtLeast(double confidence)
        {
            _atLeast = Bar(confidence);
            return this;
        }

        public IDecidesBuilder<TState, TAnswer> AtLeast(TAnswer answer, double confidence)
        {
            _bars[answer] = Bar(confidence);
            return this;
        }

        public IDecidesBuilder<TState, TAnswer> Costly(TAnswer answer)
        {
            _costly.Add(answer);
            return this;
        }

        public IDecidesBuilder<TState, TAnswer> RefusesToGuess()
        {
            _refusesToGuess = true;
            return this;
        }

        private static double Bar(double confidence) =>
            double.IsNaN(confidence) || confidence is < 0 or > 1
                ? throw new ArgumentOutOfRangeException(
                    nameof(confidence),
                    confidence,
                    "A confidence is from 0 to 1."
                )
                : confidence;

        // The decision as the host file would carry it, from the [Asks] on the asked type and the answers' descriptions.
        public DeclaredDecision Declare(TState state)
        {
            var problems = new List<string>();
            var asks = asked.GetCustomAttribute<AsksAttribute>(inherit: false);
            var name = QuestionKey.For(asked);
            if (asks is null)
                problems.Add($"{asked.Name} has no [Asks(\"...\")] saying what is asked.");
            else if (DeclaredDecision.HasUrl(asks.Question))
                problems.Add($"the question of {asked.Name} holds a URL.");
            if (!QuestionKey.IsValid(name))
                problems.Add(
                    $"{asked.Name} is asked under the key '{name}', which is not 1 to {QuestionKey.MaxLength} ASCII "
                        + "letters, digits, '_', '-' or '.'. Set one with [Asks(..., Key = \"...\")]."
                );

            var options = OptionsOf(asks, problems);
            OutcomeProblems(problems);
            WhenProblems(problems);

            if (problems.Count > 0)
                throw new ArgumentException(
                    $"The state {state} cannot decide {asked.Name}: {string.Join(' ', problems)}",
                    nameof(state)
                );

            return new DeclaredDecision(
                name,
                asks?.Question ?? "",
                kind,
                _about ?? "",
                options,
                _atLeast,
                _refusesToGuess,
                EvalAtLeast: null,
                _decider
            );
        }

        // The answers in the order the decider is offered them: a choice's members as declared, a score's levels lowest
        // value first, Yes then No, each with what it means.
        private List<(TAnswer Answer, string? Description)> Described(AsksAttribute? asks)
        {
            if (string.Equals(kind, DeclaredDecision.YesNoKind, StringComparison.Ordinal))
                return
                [
                    ((TAnswer)(object)YesNo.Yes, asks?.Yes),
                    ((TAnswer)(object)YesNo.No, asks?.No),
                ];
            var members = Enum.GetValues<TAnswer>().Distinct();
            if (string.Equals(kind, DeclaredDecision.ScoreKind, StringComparison.Ordinal))
                members = members.Order();
            return members
                .Select(m =>
                    (
                        m,
                        typeof(TAnswer)
                            .GetField(m.ToString(), BindingFlags.Public | BindingFlags.Static)
                            ?.GetCustomAttribute<DescriptionAttribute>()
                            ?.Description
                    )
                )
                .ToList();
        }

        // Each answer with its description, its bar and whether it is costly. Every one has an On; a choice's and a
        // score's say what they mean, since the decider judges by that and not by the name.
        private List<DeclaredOption> OptionsOf(AsksAttribute? asks, List<string> problems)
        {
            var described = Described(asks);
            var yesNo = string.Equals(kind, DeclaredDecision.YesNoKind, StringComparison.Ordinal);
            var options = new List<DeclaredOption>();
            foreach (var (member, description) in described)
            {
                if (description is null || (!yesNo && string.IsNullOrWhiteSpace(description)))
                {
                    if (!yesNo)
                        problems.Add(
                            $"{Answers}.{member} has no [Description]: the decider judges by it, not by the name."
                        );
                }
                else if (DeclaredDecision.HasUrl(description))
                    problems.Add($"the description of {Answers}.{member} holds a URL.");
                if (
                    !_answers.Exists(a =>
                        EqualityComparer<TAnswer>.Default.Equals(a.Answer, member)
                    )
                )
                    problems.Add($"there is no On({Answers}.{member}, ...). Every answer has one.");
                options.Add(
                    new DeclaredOption(
                        member.ToString(),
                        description,
                        _bars.TryGetValue(member, out var bar) ? bar : null,
                        _costly.Contains(member)
                    )
                );
            }
            if (described.Count < 2)
                problems.Add($"{Answers} has fewer than two answers.");
            if (described.Count > DeclaredDecision.MaxOptions)
                problems.Add($"{Answers} has more than {DeclaredDecision.MaxOptions} answers.");
            var named = _answers
                .Select(a => a.Answer)
                .Concat(_bars.Keys)
                .Concat(_costly)
                .Where(a => !Enum.IsDefined(a))
                .Distinct();
            foreach (var answer in named)
                problems.Add($"{answer} is not a member of {Answers}.");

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

        // An outcome's own rule reads only the context, and a costly answer is never taken on the decider's word alone:
        // the checks a lexicon's Decides: is held to.
        private void WhenProblems(List<string> problems)
        {
            foreach (var (answer, _, when, _) in _answers)
                if (when is not null && ReadsBeyondContext(when))
                    problems.Add(
                        $"the when of On({Answers}.{answer}, ...) reads the decide train's output: a decision's "
                            + "outcome reads the answer by its option, and reads the context for the rest. Write it "
                            + "with Rules.Field(...)."
                    );
            foreach (var answer in _costly.Where(a => Enum.IsDefined(a)).Order())
                CostlyProblems(answer, problems);
        }

        private static bool ReadsBeyondContext(Rule rule) =>
            rule switch
            {
                Rule.All all => all.Rules.Any(ReadsBeyondContext),
                Rule.Any any => any.Rules.Any(ReadsBeyondContext),
                Rule.Custom => false,
                _ => !string.Equals(
                    IrExporter.WriteRule(rule)["source"]?.GetValue<string>(),
                    "context",
                    StringComparison.Ordinal
                ),
            };

        // The first On that takes a costly answer also needs the context to agree, on a field other than the judged one
        // (or a custom rule), and a later one takes the same answer when that rule fails.
        private void CostlyProblems(TAnswer answer, List<string> problems)
        {
            var taking = _answers
                .Where(a => EqualityComparer<TAnswer>.Default.Equals(a.Answer, answer))
                .ToList();
            if (taking.Count == 0)
                return;
            var about = _about ?? "";
            if (taking[0].When is not { } when || !CostlyAnswers.Guarded(Json(when), about))
            {
                problems.Add(
                    $"On({Answers}.{answer}, ...) takes {answer}, which is costly, on the decider's answer alone. Its "
                        + $"when also reads a context field other than '{about}', or a custom rule, so a confident "
                        + "answer cannot reach it on the text alone."
                );
                return;
            }
            if (
                !taking
                    .Skip(1)
                    .Any(o => o.When is null || CostlyAnswers.Complements(Json(when), Json(o.When)))
            )
                problems.Add(
                    $"On({Answers}.{answer}, ...) takes {answer}, which is costly, and no later On({Answers}.{answer}, "
                        + $"...) takes {answer} when this rule fails: add one with no when of its own, or with the "
                        + "opposite rule."
                );
        }

        private static JsonObject Json(Rule rule) => IrExporter.WriteRule(rule).AsObject();

        // Each answer done on its option (and its own rule), unsure done on no answer, as a lexicon's outcomes are
        // composed.
        public void Route(IInvokeBuilder<TState, TTrigger> invoke)
        {
            foreach (var (answer, target, when, reduce) in _answers)
            {
                Rule taken = new Rule.OneOf(
                    RuleSource.Input,
                    DeclaredDecision.Choice,
                    [answer.ToString()]
                );
                if (when is not null)
                    taken = new Rule.All([taken, .. when is Rule.All all ? all.Rules : [when]]);
                invoke.OnDone(target, taken, reduce);
            }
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
