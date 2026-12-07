using System.ComponentModel;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json.Nodes;
using Trax.Core.Decisions;
using Trax.Core.Extensions;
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

    // The context fields each deciding state's outcome rules read, by the On that reads each: checked against the
    // state's context when the machine is built, since the context may be declared after Decides.
    private readonly Dictionary<
        TState,
        IReadOnlyList<(string Label, string Field)>
    > _decisionReads = [];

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
        _decisionReads[state] = builder.ContextReads();
        return this;
    }

    // A state that decides judges a field its context has, and its outcomes' rules read only fields it has: the
    // checks a lexicon's Decides: is held to. A state that declares no context leaves nothing to check against.
    private IEnumerable<string> DecisionProblems(TState state, DeclaredDecision decision)
    {
        if (!_contextSchemas.ContainsKey(state))
            yield break;
        var declared = _contextTypes.GetValueOrDefault(state);
        var fields = (declared?.GetProperties(BindingFlags.Public | BindingFlags.Instance) ?? [])
            .Select(MemberPath.JsonNameOf)
            .ToHashSet(StringComparer.Ordinal);
        var context = declared?.Name ?? "an empty context";
        if (!fields.Contains(decision.About))
            yield return $"the state {state} decides '{decision.Name}', and '{decision.Name}' judges "
                + $"'{decision.About}', which is not a context field of {state} ({context}). Name a field the "
                + "state's context declares in About(...).";
        foreach (var (label, field) in _decisionReads.GetValueOrDefault(state) ?? [])
            if (!fields.Contains(field.Split('.')[0]))
                yield return $"the state {state} decides '{decision.Name}', and the when of {label} reads "
                    + $"'{field}', which is not a context field of {state} ({context}). Read a field the state's "
                    + "context declares.";
    }

    // Collects one decision, and checks it as the lexicon checks a state that decides. TAnswer is the choice's enum, the
    // score's levels, or YesNo; Asked is the type whose [Asks] holds the question.
    private sealed class DecidesBuilder<TAnswer>(string kind, Type asked)
        : IDecidesBuilder<TState, TAnswer>
        where TAnswer : struct, Enum
    {
        // Each On in order: the answers it takes (one, or several for On([...])), where it goes, its own rule and reduction.
        private readonly List<(
            IReadOnlyList<TAnswer> Answers,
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
        private double? _evalAtLeast;
        private int _evalAtLeasts;
        private bool _refusesToGuess;

        private static string Answers => typeof(TAnswer).Name;

        public IDecidesBuilder<TState, TAnswer> About<TContext, TField>(
            Expression<Func<TContext, TField>> field
        )
        {
            ArgumentNullException.ThrowIfNull(field);
            var body = field.Body is UnaryExpression { NodeType: ExpressionType.Convert } u
                ? u.Operand
                : field.Body;
            if (
                body is not MemberExpression { Expression: ParameterExpression parameter }
                || parameter != field.Parameters[0]
            )
                throw new ArgumentException(
                    $"About(...) takes a top-level field of the context, like 'c => c.Field', got '{field.Body}'.",
                    nameof(field)
                );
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
            _answers.Add(([answer], target, when, reduce));
            return this;
        }

        public IDecidesBuilder<TState, TAnswer> On(
            IReadOnlyList<TAnswer> answers,
            TState target,
            Reduction? reduce = null
        )
        {
            ArgumentNullException.ThrowIfNull(answers);
            _answers.Add(([.. answers], target, null, reduce));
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
            _atLeast = Bar(confidence, nameof(confidence));
            return this;
        }

        public IDecidesBuilder<TState, TAnswer> AtLeast(TAnswer answer, double confidence)
        {
            _bars[answer] = Bar(confidence, nameof(confidence));
            return this;
        }

        public IDecidesBuilder<TState, TAnswer> EvalAtLeast(double accuracy)
        {
            _evalAtLeast = Bar(accuracy, nameof(accuracy));
            _evalAtLeasts++;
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

        // A confidence or an accuracy: from 0 to 1, as the lexicon's 'at', 'At least:' and 'Eval: at least' are.
        private static double Bar(double value, string name) =>
            double.IsNaN(value) || value is < 0 or > 1
                ? throw new ArgumentOutOfRangeException(name, value, $"A {name} is from 0 to 1.")
                : value;

        // How a message names an On: by its one answer, or by the list it was given.
        private static string Label(IReadOnlyList<TAnswer> answers) =>
            answers.Count == 1
                ? $"On({Answers}.{answers[0]}, ...)"
                : $"On([{string.Join(", ", answers.Select(a => $"{Answers}.{a}"))}], ...)";

        // The decision as the host file would carry it, from the [Asks] on the asked type and the answers' descriptions.
        public DeclaredDecision Declare(TState state)
        {
            var problems = new List<string>();
            var asks = asked.GetCustomAttribute<AsksAttribute>(inherit: false);
            var name = QuestionKey.For(asked);
            if (asks is null)
                problems.Add($"{asked.Name} has no [Asks(\"...\")] saying what is asked.");
            else if (string.IsNullOrWhiteSpace(asks.Question))
                problems.Add(
                    $"the question of {asked.Name} is blank. A model sees only the question and its answers, so "
                        + "say what is being judged."
                );
            else if (DeclaredDecision.HasUrl(asks.Question))
                problems.Add($"the question of {asked.Name} holds a URL.");
            if (!QuestionKey.IsValid(name))
                problems.Add(
                    $"{asked.Name} is asked under the key '{name}', which is not 1 to {QuestionKey.MaxLength} ASCII "
                        + "letters, digits, '_', '-' or '.'. Set one with [Asks(..., Key = \"...\")]."
                );

            var options = OptionsOf(asks, problems);
            if (_evalAtLeasts > 1)
                problems.Add("EvalAtLeast(...) is already given, and is given once.");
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
                _evalAtLeast,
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
                if (!QuestionKey.IsValid(member.ToString()))
                    problems.Add(
                        $"{Answers}.{member} is not 1 to {QuestionKey.MaxLength} ASCII letters, digits, '_', '-' or "
                            + "'.': an answer's name is the option the decider is offered."
                    );
                if (!_answers.Exists(a => a.Answers.Contains(member)))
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
                .SelectMany(a => a.Answers)
                .Concat(_bars.Keys)
                .Concat(_costly)
                .Where(a => !Enum.IsDefined(a))
                .Distinct();
            foreach (var answer in named)
                problems.Add($"{answer} is not a member of {Answers}.");

            return options;
        }

        // Where the answers go: each On takes at least one answer, each once; the judged field, every answer, an unsure
        // answer unless it refuses to guess, a failure and a cancel, each once.
        private void OutcomeProblems(List<string> problems)
        {
            foreach (var (answers, _, _, _) in _answers)
                if (answers.Count == 0)
                    problems.Add($"{Label(answers)} takes no answer: name at least one.");
                else
                    foreach (var twice in answers.CountBy(a => a).Where(c => c.Value > 1))
                        problems.Add($"{Label(answers)} names {Answers}.{twice.Key} twice.");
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
            foreach (var (answers, _, when, _) in _answers)
                if (when is not null && ReadsBeyondContext(when))
                    problems.Add(
                        $"the when of {Label(answers)} reads the decide train's output: a decision's "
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
            var taking = _answers.Where(a => a.Answers.Contains(answer)).ToList();
            if (taking.Count == 0)
                return;
            var about = _about ?? "";
            if (taking[0].When is not { } when || !CostlyAnswers.Guarded(Json(when), about))
            {
                problems.Add(
                    $"{Label(taking[0].Answers)} takes {answer}, which is costly, on the decider's answer alone. Its "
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
                    $"{Label(taking[0].Answers)} takes {answer}, which is costly, and no later On({Answers}.{answer}, "
                        + $"...) takes {answer} when this rule fails: add one with no when of its own, or with the "
                        + "opposite rule."
                );
        }

        private static JsonObject Json(Rule rule) => IrExporter.WriteRule(rule).AsObject();

        // The context field each On's own rule reads, by the On: custom rules read nothing the builder can name.
        public IReadOnlyList<(string Label, string Field)> ContextReads() =>
            [
                .. _answers
                    .Where(a => a.When is not null)
                    .SelectMany(a =>
                        FieldsOf(Json(a.When.NotNull())).Select(field => (Label(a.Answers), field))
                    ),
            ];

        private static IEnumerable<string> FieldsOf(JsonObject rule)
        {
            if (CostlyAnswers.IsKind(rule, "all") || CostlyAnswers.IsKind(rule, "any"))
                return rule["rules"]
                    .NotNull()
                    .AsArray()
                    .SelectMany(r => FieldsOf(r.NotNull().AsObject()));
            if (
                CostlyAnswers.IsKind(rule, "custom")
                || !string.Equals(
                    rule["source"]?.GetValue<string>(),
                    "context",
                    StringComparison.Ordinal
                )
            )
                return [];
            return rule["field"]?.GetValue<string>() is { } field ? [field] : [];
        }

        // Each answer done on its option (and its own rule), unsure done on no answer, as a lexicon's outcomes are
        // composed.
        public void Route(IInvokeBuilder<TState, TTrigger> invoke)
        {
            foreach (var (answers, target, when, reduce) in _answers)
            {
                Rule taken = new Rule.OneOf(
                    RuleSource.Input,
                    DeclaredDecision.Choice,
                    [.. answers.Select(a => a.ToString())]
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
