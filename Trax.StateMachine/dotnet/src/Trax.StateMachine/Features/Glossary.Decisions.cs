using System.Text.Json.Nodes;
using Trax.Core.Extensions;

namespace Trax.StateMachine.Features;

/// <summary>
/// A state that decides: it runs the library train that asks its decision (<see cref="DeclaredDecision.Train"/>),
/// given only the judged field, and routes on the answer by option. The glossary says the decision and the
/// outcomes; the train, its input and output, each outcome's rule on the answer and an in-memory run's examples follow
/// from them and are filled in here.
/// </summary>
internal sealed partial record Glossary
{
    private const string Done = "done";
    private const string Unsure = "unsure";
    private const string Failed = "failed";
    private const string Cancelled = "cancelled";

    private static GlossaryInvoke ReadDecides(
        At at,
        string state,
        JsonObject invoke,
        IReadOnlyDictionary<string, DeclaredDecision> decisions
    )
    {
        at.Closed(invoke, "decides", "outcomes");
        var name = Names.MachineIdAt(at["decides"], at.Required(invoke, "decides"));
        if (!decisions.TryGetValue(name, out var decision))
            throw at["decides"].Fail($"'{name}' is not a decision.");
        var read = new List<DecisionOutcome>();
        var outcomes = Map(
            at["outcomes"],
            at.Required(invoke, "outcomes"),
            1,
            Names.PhraseAt,
            (a, phrase, outcome) =>
            {
                var o = ReadDecisionOutcome(a, phrase, outcome, decision);
                read.Add(o);
                return Composed(o);
            }
        );
        var examples = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var o in read)
            if (string.Equals(o.Kind, Done, StringComparison.Ordinal))
                examples[o.Phrase] = DeclaredDecision.Example(o.Answers[0]);
            else if (string.Equals(o.Kind, Unsure, StringComparison.Ordinal))
                examples[o.Phrase] = DeclaredDecision.Example(answer: null);
        return new GlossaryInvoke(
            state,
            DeclaredDecision.Train,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [DeclaredDecision.AboutInput] = decision.About,
            },
            DeclaredDecision.Output(),
            [DeclaredDecision.Choice, DeclaredDecision.Confidence],
            outcomes,
            examples
        )
        {
            Decision = decision,
            DecisionOutcomes = read,
        };
    }

    private static DecisionOutcome ReadDecisionOutcome(
        At at,
        string phrase,
        JsonObject outcome,
        DeclaredDecision decision
    )
    {
        at.Closed(outcome, "outcome", "answers", "when");
        var kind = at["outcome"]
            .OneOf(at.Required(outcome, "outcome"), Done, Unsure, Failed, Cancelled);
        if (!string.Equals(kind, Done, StringComparison.Ordinal))
        {
            foreach (var key in new[] { "answers", "when" })
                if (outcome.ContainsKey(key))
                    throw at[key].Fail($"is not a key a {kind} outcome has: only a done one does.");
            return new DecisionOutcome(phrase, kind, [], When: null);
        }
        var answers = at["answers"].Distinct(at.Required(outcome, "answers"), 1, Names.MemberAt);
        for (var i = 0; i < answers.Count; i++)
            if (
                !decision.Options.Any(o =>
                    string.Equals(o.Name, answers[i], StringComparison.Ordinal)
                )
            )
                throw at["answers"]
                    [i]
                    .Fail($"'{answers[i]}' is not an answer the decision '{decision.Name}' gives.");
        var when = outcome.ContainsKey("when") ? IrShapes.Rule(at["when"], outcome["when"]) : null;
        return new DecisionOutcome(phrase, kind, answers, when);
    }

    // The outcome as the IR routes it: a done one on the answer taken (and its context rule), an unsure one on no
    // answer at all.
    private static GlossaryOutcome Composed(DecisionOutcome o)
    {
        if (string.Equals(o.Kind, Unsure, StringComparison.Ordinal))
            return new GlossaryOutcome(
                o.Phrase,
                Done,
                new JsonObject
                {
                    ["rule"] = "absent",
                    ["source"] = "input",
                    ["field"] = DeclaredDecision.Choice,
                },
                Reduce: null
            );
        if (!string.Equals(o.Kind, Done, StringComparison.Ordinal))
            return new GlossaryOutcome(o.Phrase, o.Kind, When: null, Reduce: null);
        var answer = new JsonObject
        {
            ["rule"] = "oneOf",
            ["source"] = "input",
            ["field"] = DeclaredDecision.Choice,
            ["values"] = new JsonArray(o.Answers.Select(a => (JsonNode?)a).ToArray()),
        };
        if (o.When is not { } when)
            return new GlossaryOutcome(o.Phrase, Done, answer, Reduce: null);
        var rules = new JsonArray { answer };
        if (IsKind(when, "all"))
            foreach (var rule in when["rules"].NotNull().AsArray())
                rules.Add(rule?.DeepClone());
        else
            rules.Add(when.DeepClone());
        return new GlossaryOutcome(
            o.Phrase,
            Done,
            new JsonObject { ["rule"] = "all", ["rules"] = rules },
            Reduce: null
        );
    }

    private static bool IsKind(JsonObject rule, string kind) =>
        string.Equals(rule["rule"]?.GetValue<string>(), kind, StringComparison.Ordinal);

    // A state that decides judges a field it has, routes every answer, the unsure one unless the decision refuses to
    // guess, a failure and a cancellation; reads only its context besides the answer; and never takes a costly answer
    // on the decider's word alone.
    private static void CheckDecides(
        At v,
        GlossaryMachine machine,
        GlossaryInvoke invoke,
        DeclaredDecision decision
    )
    {
        var context = machine
            .ContextOf(invoke.State)
            .Select(f => f.NotNull()["name"].NotNull().GetValue<string>())
            .ToHashSet(StringComparer.Ordinal);
        if (!context.Contains(decision.About))
            throw v["decides"]
                .Fail(
                    $"'{decision.Name}' judges '{decision.About}', which is not a context field of {invoke.State}."
                );
        var outcomes = invoke.DecisionOutcomes;
        foreach (var option in decision.Options)
            if (!Taking(outcomes, option.Name).Any())
                throw v["decides"]
                    .Fail(
                        $"has no outcome for '{option.Name}', an answer the decision '{decision.Name}' gives. Every answer has one."
                    );

        var unsure = Of(outcomes, Unsure);
        if (decision.RefusesToGuess && unsure.Count > 0)
            throw v["outcomes"]
                [unsure[0].Phrase]
                .Fail(
                    $"is for an unsure answer, and the decision '{decision.Name}' refuses to guess: an answer it is unsure of fails."
                );
        if (!decision.RefusesToGuess && unsure.Count == 0)
            throw v["decides"]
                .Fail(
                    $"has no outcome for an unsure answer, and the decision '{decision.Name}' does not say it refuses to guess."
                );
        One(v, unsure, "an unsure answer");
        var failed = Of(outcomes, Failed);
        if (failed.Count == 0)
            throw v["decides"].Fail("has no outcome for when it fails.");
        One(v, failed, "when it fails");
        var cancelled = Of(outcomes, Cancelled);
        if (cancelled.Count == 0)
            throw v["decides"].Fail("has no outcome for when it is called off.");
        One(v, cancelled, "when it is called off");

        foreach (var o in outcomes.Where(o => o.When is not null))
            ContextOnly(v["outcomes"][o.Phrase]["when"], o.When.NotNull(), context, invoke.State);

        foreach (var option in decision.Options.Where(o => o.Costly))
            Costly(v, decision, option.Name, Taking(outcomes, option.Name).ToList());
    }

    private static IEnumerable<DecisionOutcome> Taking(
        IReadOnlyList<DecisionOutcome> outcomes,
        string answer
    ) =>
        outcomes.Where(o =>
            string.Equals(o.Kind, Done, StringComparison.Ordinal)
            && o.Answers.Contains(answer, StringComparer.Ordinal)
        );

    private static List<DecisionOutcome> Of(IReadOnlyList<DecisionOutcome> outcomes, string kind) =>
        outcomes.Where(o => string.Equals(o.Kind, kind, StringComparison.Ordinal)).ToList();

    private static void One(At v, List<DecisionOutcome> outcomes, string what)
    {
        if (outcomes.Count > 1)
            throw v["outcomes"]
                [outcomes[1].Phrase]
                .Fail(
                    $"is a second outcome for {what}, after '{outcomes[0].Phrase}'; there is one."
                );
    }

    // A decision's outcome reads the answer by its option and nothing else but the context.
    private static void ContextOnly(At at, JsonObject rule, HashSet<string> context, string state)
    {
        if (IsKind(rule, "all") || IsKind(rule, "any"))
        {
            var rules = rule["rules"].NotNull().AsArray();
            for (var i = 0; i < rules.Count; i++)
                ContextOnly(at["rules"][i], rules[i].NotNull().AsObject(), context, state);
            return;
        }
        if (IsKind(rule, "custom"))
            return;
        if (!string.Equals(rule["source"]?.GetValue<string>(), "context", StringComparison.Ordinal))
            throw at["source"]
                .Fail(
                    "must be the context: a decision's outcome reads the answer by its option, and the context for the rest."
                );
        var field = rule["field"].NotNull().GetValue<string>();
        if (!context.Contains(field))
            throw at["field"].Fail($"'{field}' is not a context field of {state}.");
    }

    // The first outcome that takes a costly answer also needs the context to agree, on a field other than the judged
    // one (or a custom rule), and a later outcome takes the same answer when that rule fails. A confidence is whatever
    // the text talks the decider into, so the text alone never reaches the costly state.
    private static void Costly(
        At v,
        DeclaredDecision decision,
        string answer,
        List<DecisionOutcome> taking
    )
    {
        var first = taking[0];
        var at = v["outcomes"][first.Phrase];
        if (first.When is not { } when || !Guarded(when, decision.About))
            throw at.Fail(
                $"takes '{answer}', which is costly, on the decider's answer alone. Its rule also reads a context field "
                    + $"other than '{decision.About}', or a custom rule, so a confident answer cannot reach it on the text alone."
            );
        if (!taking.Skip(1).Any(o => o.When is null || Complements(when, o.When)))
            throw at.Fail(
                $"takes '{answer}', which is costly, and no later outcome takes '{answer}' when this rule fails: add one "
                    + "with no rule of its own, or with the opposite rule."
            );
    }

    // Whether the rule cannot hold on the judged field alone: some part of every way it can hold reads another context
    // field or a custom rule.
    private static bool Guarded(JsonObject rule, string about)
    {
        if (IsKind(rule, "custom"))
            return true;
        if (IsKind(rule, "all"))
            return rule["rules"]
                .NotNull()
                .AsArray()
                .Any(r => Guarded(r.NotNull().AsObject(), about));
        if (IsKind(rule, "any"))
            return rule["rules"]
                .NotNull()
                .AsArray()
                .All(r => Guarded(r.NotNull().AsObject(), about));
        return string.Equals(
                rule["source"]?.GetValue<string>(),
                "context",
                StringComparison.Ordinal
            ) && !string.Equals(rule["field"]?.GetValue<string>(), about, StringComparison.Ordinal);
    }

    // Whether b holds exactly where a fails, for one comparison each on the same field.
    private static bool Complements(JsonObject a, JsonObject b)
    {
        string? Str(JsonObject r, string key) => r[key] is JsonValue v ? v.ToJsonString() : null;
        if (
            !string.Equals(Str(a, "source"), Str(b, "source"), StringComparison.Ordinal)
            || !string.Equals(Str(a, "field"), Str(b, "field"), StringComparison.Ordinal)
            || a["source"] is null
        )
            return false;
        var kindA = a["rule"].NotNull().GetValue<string>();
        var kindB = b["rule"].NotNull().GetValue<string>();
        if (kindA is "present" or "absent")
            return (kindA, kindB) is ("present", "absent") or ("absent", "present");
        if (!string.Equals(kindA, kindB, StringComparison.Ordinal))
            return false;
        if (kindA is "boolEquals")
            return a["value"].NotNull().GetValue<bool>() != b["value"].NotNull().GetValue<bool>();
        if (kindA is not ("compare" or "count" or "length"))
            return false;
        if (a["value"].NotNull().GetValue<double>() != b["value"].NotNull().GetValue<double>())
            return false;
        return (a["op"].NotNull().GetValue<string>(), b["op"].NotNull().GetValue<string>())
            is
                ("gt", "lte")
                or
                ("lte", "gt")
                or
                ("gte", "lt")
                or
                ("lt", "gte");
    }

    // A decision no machine makes is a question nobody asks.
    private void CheckDecisionsUsed(At at)
    {
        var used = Machines
            .Values.SelectMany(m => m.Invokes.Values)
            .Select(i => i.Decision?.Name)
            .ToHashSet(StringComparer.Ordinal);
        foreach (var name in Decisions.Keys.Where(n => !used.Contains(n)))
            throw at["decisions"]
                [name]
                .Fail(
                    "is a decision no machine makes: a machine's 'Decides: <decision> in <State>' makes it."
                );
    }
}
