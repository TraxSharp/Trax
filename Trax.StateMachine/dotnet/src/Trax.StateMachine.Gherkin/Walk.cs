using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Trax.Core.Extensions;
using Trax.StateMachine.Features;

namespace Trax.StateMachine.Gherkin;

/// <summary>
/// Walks one scenario's steps over the instances it names, recording every trigger fired and what its Thens say it did.
/// A Given sets an instance up, a When fires, and the Thens after a When settle it. An unresolved Given or When is a
/// problem; an unresolved Then is a step about the UI.
/// </summary>
internal sealed class Walk
{
    private readonly Glossary _glossary;
    private readonly FeatureScenario _scenario;
    private readonly Dictionary<string, string> _people = new(StringComparer.Ordinal);
    private readonly Dictionary<InstanceKey, Instance> _instances = [];
    private Pending? _pending;

    // Set by RefusedAct when a reader of every owner's instances acts on another's without the trigger's grant: the
    // act stands only if its Thens say the person is not allowed, as the server refuses it.
    private string? _ungranted;

    // A When that was refused: its Thens say nothing more, so they are not checked.
    private bool _refusedWhen;

    // The scenario's clock, which only time passing moves, and whether the last When was time passing.
    private TimeSpan _clock;
    private bool _afterTime;

    // View steps after a When, read once it is settled.
    private readonly List<(FeatureStep Step, Meaning.ViewShows View)> _views = [];
    private InstanceKey? _timed;

    private Walk(FeatureScenario scenario, Glossary glossary)
    {
        _scenario = scenario;
        _glossary = glossary;
    }

    internal FeatureScenario Scenario => _scenario;
    internal List<Problem> Problems { get; } = [];
    internal List<Problem> UiSteps { get; } = [];
    internal List<Observation> Observations { get; } = [];
    internal List<OutcomeObservation> Outcomes { get; } = [];
    internal List<StartObservation> Starts { get; } = [];
    internal List<TimerObservation> Timers { get; } = [];
    internal List<StayObservation> Stays { get; } = [];
    internal List<PolicyObservation> Policies { get; } = [];
    internal List<ViewObservation> Views { get; } = [];

    /// <summary>Each step with its meaning, for the replay; a step with none is left out.</summary>
    internal List<(FeatureStep Step, Meaning Meaning)> Steps { get; } = [];

    internal sealed class Instance(string? state, JsonObject context, TimeSpan entered)
    {
        public string? State { get; private set; } = state;
        public JsonObject Context { get; set; } = context;

        /// <summary>Whether a Given set the instance's state or context since it last moved.</summary>
        public bool Arranged { get; set; }

        /// <summary>The value a Given gave each lookup for this instance's moves, in place of its example.</summary>
        public Dictionary<string, JsonNode?> Lookups { get; } = new(StringComparer.Ordinal);

        /// <summary>When, on the scenario's clock, the instance entered its state: a timer counts from here.</summary>
        public TimeSpan Entered { get; private set; } = entered;

        public void Enter(string state, TimeSpan at)
        {
            State = state;
            Entered = at;
            Arranged = false;
        }
    }

    private sealed record Pending(
        Meaning When,
        InstanceKey Key,
        string From,
        JsonObject Context,
        JsonObject? Input,
        long Line,
        bool Arranged = false
    )
    {
        /// <summary>The facts the When was sent with.</summary>
        public Facts Facts { get; init; } = Facts.None;

        /// <summary>
        /// Why the act may not stand, when a reader acted on another's instance without the trigger's grant; null
        /// otherwise. Its Thens must say the person is not allowed.
        /// </summary>
        public string? Ungranted { get; init; }

        public List<Meaning> Thens { get; } = [];

        // Other instances the Thens say moved: what the When set off, which is a policy reacting to it.
        public List<(InstanceKey Key, string To, long Line)> Cascades { get; } = [];
    }

    internal static Walk Run(FeatureScenario scenario, Glossary glossary, StepResolver resolver)
    {
        var walk = new Walk(scenario, glossary);
        foreach (var step in scenario.Steps)
        {
            var meaning = resolver.Resolve(
                step.Text,
                walk._people,
                out var problem,
                out var unresolved
            );
            if (meaning is null)
            {
                if (unresolved && step.Kind == StepKind.Then)
                    walk.UiSteps.Add(new Problem(scenario.File, step.Line, step.Text));
                else
                    walk.Fail(step.Line, problem.NotNull());
                continue;
            }
            walk.Steps.Add((step, meaning));
            switch (step.Kind)
            {
                case StepKind.Given:
                    walk.Given(step, meaning);
                    break;
                case StepKind.When:
                    walk.Settle();
                    walk._afterTime = false;
                    var problems = walk.Problems.Count;
                    walk.When(step, meaning);
                    walk._refusedWhen = walk.Problems.Count > problems;
                    break;
                default:
                    if (!walk._refusedWhen)
                        walk.Then(step, meaning);
                    break;
            }
        }
        walk.Settle();
        return walk;
    }

    private void Fail(long line, string message) =>
        Problems.Add(
            new Problem(
                _scenario.File,
                line,
                $"{message} (scenario '{_scenario.Name}', {_scenario.Id})"
            )
        );

    private void Given(FeatureStep step, Meaning meaning)
    {
        switch (meaning)
        {
            case Meaning.Named p:
                if (
                    _people.TryGetValue(p.Name, out var actor)
                    && !string.Equals(actor, p.Actor, StringComparison.Ordinal)
                )
                    Fail(
                        step.Line,
                        $"{p.Name} is already {_glossary.Actors[actor].Noun} in this scenario."
                    );
                _people[p.Name] = p.Actor;
                break;
            case Meaning.Start s:
                GivenStart(step, s);
                break;
            case Meaning.InState { Still: false } s:
                var arranged = InstanceAt(new InstanceKey(s.Machine, s.Owner, s.Key));
                arranged.Enter(s.State, _clock);
                arranged.Arranged = true;
                break;
            case Meaning.Guard g:
                GivenGuard(step, g);
                break;
            default:
                Fail(
                    step.Line,
                    $"'{step.Text}' is not something a Given sets up. Write it as a When or a Then."
                );
                break;
        }
    }

    private void GivenStart(FeatureStep step, Meaning.Start s)
    {
        var key = new InstanceKey(s.Machine, s.Person);
        if (_instances.ContainsKey(key))
            Fail(
                step.Line,
                $"{s.Person} already has a {_glossary.Machines[s.Machine].Reference} in this scenario."
            );
        _instances[key] = new Instance(
            Initial(s.Machine),
            InitialContext(_glossary.Machines[s.Machine]),
            _clock
        );
        Starts.Add(new StartObservation(s.Machine, _people[s.Person], _scenario, step.Line));
    }

    private void GivenGuard(FeatureStep step, Meaning.Guard g)
    {
        var instance = InstanceAt(new InstanceKey(g.Machine, g.Owner, g.Key));
        var machine = _glossary.Machines[g.Machine];
        var now = ScenarioClock.Start + _clock;
        if (Satisfy.Lookup(machine, g.Name, g.Holds, now, out var looked) is { } lookup)
        {
            if (looked is not null)
                Fail(step.Line, looked);
            else
                instance.Lookups[lookup.Name] = lookup.Value;
            return;
        }
        if (
            Satisfy.Context(machine, g.Name, g.Holds, instance.Context, now, out var why) is
            { } context
        )
        {
            instance.Context = context;
            instance.Arranged = true;
        }
        else
            Fail(step.Line, why.NotNull());
    }

    private void When(FeatureStep step, Meaning meaning)
    {
        switch (meaning)
        {
            case Meaning.Act or Meaning.Happens:
                WhenFires(step, meaning);
                break;
            case Meaning.Outcome o:
                WhenOutcome(step, o);
                break;
            case Meaning.Passes p:
                if (_clock > TimeSpan.MaxValue - p.Time)
                {
                    Fail(
                        step.Line,
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"'{step.Text}' adds up to more time than a clock holds ({TimeSpan.MaxValue.Days} days)."
                        )
                    );
                    return;
                }
                _clock += p.Time;
                _afterTime = true;
                _timed = null;
                return;
            default:
                Fail(
                    step.Line,
                    $"'{step.Text}' is not something a When does. Write it as a Given or a Then."
                );
                break;
        }
    }

    // A trigger fired by a person or by no one: what it fires on, and what it was sent with.
    private void WhenFires(FeatureStep step, Meaning meaning)
    {
        var (machine, owner, instanceKey, trigger, input) = meaning switch
        {
            Meaning.Act a => (a.Machine, a.Owner, (string?)null, a.Trigger, a.Input),
            Meaning.Happens h => (h.Machine, h.Owner, h.Key, h.Trigger, h.Input),
            _ => throw new InvalidOperationException(),
        };
        // A person acts on their own instance, and a system machine is moved by the server alone (ADR
        // 0058).
        if (meaning is Meaning.Act act && RefusedAct(step, act))
            return;
        // An effect's trigger is sent by its instance's owner, and the effect runner fires it with the receipt,
        // which an in-memory run takes from the glossary's example.
        if (_glossary.Machines[machine].Triggers[trigger].Effect is { } effect)
        {
            if (meaning is Meaning.Happens)
            {
                Fail(
                    step.Line,
                    $"'{step.Text}' sends an effect with no person, and an effect's trigger is sent by its owner."
                );
                return;
            }
            input = new JsonObject { [Glossary.ReceiptField] = effect.Example };
        }
        var key = new InstanceKey(machine, owner, instanceKey);
        if (!_instances.TryGetValue(key, out var instance) || instance.State is null)
        {
            Fail(
                step.Line,
                $"'{step.Text}' fires on {Name(key)}, and the scenario has not said what state it is in. Give it with a Given."
            );
            return;
        }
        _pending = new Pending(
            meaning,
            key,
            instance.State,
            (JsonObject)instance.Context.DeepClone(),
            input,
            step.Line,
            instance.Arranged
        )
        {
            Facts = FactsOf(key.Machine, instance),
            Ungranted = meaning is Meaning.Act ? _ungranted : null,
        };
    }

    // The facts of a move of the instance now: the scenario's time and its lookups.
    private Facts FactsOf(string machine, Instance instance) =>
        ScenarioClock.At(
            ScenarioClock.Start + _clock,
            _glossary.Machines.GetValueOrDefault(machine),
            instance.Lookups
        );

    // True when the person may not fire on the instance: a system machine, or another person's.
    private bool RefusedAct(FeatureStep step, Meaning.Act act)
    {
        _ungranted = null;
        var acted = _glossary.Machines[act.Machine];
        if (acted.IsSystem)
        {
            Fail(
                step.Line,
                $"'{step.Text}': {act.Person} fires {acted.Reference}, and only the server moves a system machine. Say what happens instead: '{acted.Reference} ...'."
            );
            return true;
        }
        // A trigger the person's actor moves across owners (Moved by:) fires on another's instance.
        if (
            !string.Equals(act.Owner, act.Person, StringComparison.Ordinal)
            && !acted
                .Triggers[act.Trigger]
                .MovedBy.Contains(_people[act.Person], StringComparer.Ordinal)
        )
        {
            var message =
                $"'{step.Text}': {act.Person} acts on {act.Owner}'s {acted.Reference}. A person acts on their own, unless the trigger is moved by their actor ('Moved by:' under it).";
            // A reader of every owner's instances may be shown refused: the server tells them FORBIDDEN.
            if (acted.ReadBy.Contains(_people[act.Person], StringComparer.Ordinal))
            {
                _ungranted = message;
                return false;
            }
            Fail(step.Line, message);
            return true;
        }
        return false;
    }

    private void WhenOutcome(FeatureStep step, Meaning.Outcome o)
    {
        var waiting = _instances
            .Where(i =>
                string.Equals(i.Key.Machine, o.Machine, StringComparison.Ordinal)
                && string.Equals(i.Value.State, o.State, StringComparison.Ordinal)
            )
            .ToList();
        if (waiting.Count != 1)
        {
            Fail(
                step.Line,
                waiting.Count == 0
                    ? Undecided(step, o)
                        ?? $"'{step.Text}' is an outcome of {o.State}, and no {_glossary.Machines[o.Machine].Reference} in this scenario is in it."
                    : $"'{step.Text}' is an outcome of {o.State}, and more than one {_glossary.Machines[o.Machine].Reference} here is in it."
            );
            return;
        }
        _pending = new Pending(
            o,
            waiting[0].Key,
            o.State,
            (JsonObject)waiting[0].Value.Context.DeepClone(),
            Input: null,
            step.Line
        );
    }

    // When the machine waits on a decision in another state, the outcome the When names is one that decision lacks:
    // said with the outcomes it has, or null when no instance of the machine waits on a decision.
    private string? Undecided(FeatureStep step, Meaning.Outcome o)
    {
        var machine = _glossary.Machines[o.Machine];
        foreach (
            var instance in _instances.Where(i =>
                string.Equals(i.Key.Machine, o.Machine, StringComparison.Ordinal)
            )
        )
            if (
                instance.Value.State is { } state
                && machine.Invokes.TryGetValue(state, out var deciding)
                && deciding.Decision is { } decision
            )
                return $"'{step.Text}' is not an outcome of the decision '{decision.Name}' {machine.Reference} waits on in {state}: "
                    + string.Join(", ", deciding.Outcomes.Keys.Select(k => $"'{k}'"))
                    + $" are. It is an outcome of {o.State}.";
        return null;
    }

    private void Then(FeatureStep step, Meaning meaning)
    {
        if (_afterTime && meaning is Meaning.InState timed)
        {
            AfterTime(step, timed);
            return;
        }
        switch (meaning)
        {
            case Meaning.InState s
                when _pending is not null
                    && _pending.Key == new InstanceKey(s.Machine, s.Owner, s.Key):
                ThenPendingInState(step, s, _pending);
                break;
            case Meaning.Told or Meaning.Denied:
                ThenAnswered(step, meaning);
                break;
            case Meaning.InState { Still: false } s
                when _pending is not null
                    && _instances.TryGetValue(
                        new InstanceKey(s.Machine, s.Owner, s.Key),
                        out var other
                    )
                    && other.State is not null
                    && !string.Equals(other.State, s.State, StringComparison.Ordinal):
                _pending.Cascades.Add(
                    (new InstanceKey(s.Machine, s.Owner, s.Key), s.State, step.Line)
                );
                break;
            case Meaning.InState s:
                ThenUnmoved(step, s);
                break;
            case Meaning.ViewShows v when _pending is not null:
                // Read once the When is settled, so the view shows what the When did.
                _views.Add((step, v));
                break;
            case Meaning.ViewShows v:
                CheckView(step, v);
                break;
            case Meaning.Guard g:
                ThenGuard(step, g);
                break;
            default:
                Fail(
                    step.Line,
                    $"'{step.Text}' is not something a Then checks. Write it as a Given or a When."
                );
                break;
        }
    }

    private static void ThenPendingInState(FeatureStep step, Meaning.InState s, Pending pending)
    {
        // After another instance moved, a Then naming this one in another state than its first Then is a
        // policy that came back to it: the Thens follow the cascade in order (EFF-220).
        if (
            !s.Still
            && pending.Cascades.Count > 0
            && pending.Thens.OfType<Meaning.InState>().Any(t => !t.Still)
            && pending.Cascades[^1].Key != pending.Key
            && !string.Equals(
                pending.Thens.OfType<Meaning.InState>().Last(t => !t.Still).State,
                s.State,
                StringComparison.Ordinal
            )
        )
            pending.Cascades.Add((pending.Key, s.State, step.Line));
        else
            pending.Thens.Add(s);
    }

    // A told or a not-allowed Then answers the act of the person it names.
    private void ThenAnswered(FeatureStep step, Meaning meaning)
    {
        var person = meaning is Meaning.Told t ? t.Person : ((Meaning.Denied)meaning).Person;
        if (
            _pending?.When is Meaning.Act act
            && string.Equals(act.Person, person, StringComparison.Ordinal)
        )
            _pending.Thens.Add(meaning);
        else
            Fail(
                step.Line,
                $"'{step.Text}' answers no act of {person}'s. It follows the When in which {person} acts."
            );
    }

    private void ThenUnmoved(FeatureStep step, Meaning.InState s)
    {
        var key = new InstanceKey(s.Machine, s.Owner, s.Key);
        if (
            !_instances.TryGetValue(key, out var instance)
            || !string.Equals(instance.State, s.State, StringComparison.Ordinal)
        )
            Fail(
                step.Line,
                $"'{step.Text}': {Name(key)} is {(instance?.State ?? "not started")} here, and nothing in this scenario moves it."
            );
    }

    private void ThenGuard(FeatureStep step, Meaning.Guard g)
    {
        var guarded = InstanceAt(new InstanceKey(g.Machine, g.Owner, g.Key));
        var guard = _glossary.Machines[g.Machine].Guards[g.Name];
        if (
            RuleEvaluator.Evaluate(
                IrMachine.ReadRule(guard.Rule),
                guarded.Context,
                input: null,
                _glossary.Machines[g.Machine].ExampleRules,
                FactsOf(g.Machine, guarded)
            ) != g.Holds
        )
            Fail(
                step.Line,
                $"'{step.Text}' does not hold of {Name(new InstanceKey(g.Machine, g.Owner, g.Key))} here."
            );
    }

    // A Then after time passed: the instance moved, which is its state's timer firing, or it is still where it was,
    // which says the timer is longer than it has been there. Only one machine moves by time in one pass; another
    // changing after it is a policy reacting to the first.
    private void AfterTime(FeatureStep step, Meaning.InState s)
    {
        var key = new InstanceKey(s.Machine, s.Owner, s.Key);
        if (!_instances.TryGetValue(key, out var instance) || instance.State is null)
        {
            Fail(
                step.Line,
                $"'{step.Text}': the scenario has not said what state {Name(key)} is in."
            );
            return;
        }
        var elapsed = _clock - instance.Entered;
        if (string.Equals(instance.State, s.State, StringComparison.Ordinal))
        {
            Stays.Add(new StayObservation(s.Machine, s.State, elapsed, _scenario, step.Line));
            return;
        }
        if (s.Still)
        {
            Fail(
                step.Line,
                $"'{step.Text}': {Name(key)} is {instance.State} here, so it cannot still be {s.State}."
            );
            return;
        }
        if (
            _timed is { } first
            && !string.Equals(first.Machine, key.Machine, StringComparison.Ordinal)
        )
        {
            // Another machine moving after the first, in one pass of time, is a policy reacting to the first.
            Policies.Add(
                new PolicyObservation(
                    first.Machine,
                    first.Owner,
                    _instances[first].State.NotNull(),
                    key.Machine,
                    key.Owner,
                    instance.State,
                    s.State,
                    _scenario,
                    step.Line
                )
            );
            instance.Enter(s.State, _clock);
            return;
        }
        _timed = key;
        Timers.Add(
            new TimerObservation(s.Machine, instance.State, elapsed, s.State, _scenario, step.Line)
        );
        instance.Enter(s.State, _clock);
    }

    // What the When did, from its Thens: moved to the state they name, refused (told or still), or not allowed.
    private void Settle()
    {
        SettleWhen();
        foreach (var (step, view) in _views)
            CheckView(step, view);
        _views.Clear();
    }

    // A person reading a view: recorded for its readers, and the value checked against what their instances show.
    private void CheckView(FeatureStep step, Meaning.ViewShows v)
    {
        Views.Add(new ViewObservation(v.View, _people[v.Person], _scenario, step.Line));
        var shown = ViewValues.Shown(
            _glossary.Views[v.View],
            v.Field,
            v.Person,
            _instances.Select(i => (i.Key, i.Value.State, i.Value.Context)),
            ViewValues.ReadsAll(_glossary, _glossary.Views[v.View], v.Field, _people[v.Person])
        );
        if (!shown.Contains(v.Value, StringComparer.Ordinal))
            Fail(
                step.Line,
                $"'{step.Text}': {v.Person}'s {v.View} show {v.Field} {(shown.Count == 0 ? "nothing, since the scenario has no instance it reads" : string.Join(" or ", shown.Select(s => $"\"{s}\"")))}."
            );
    }

    private void SettleWhen()
    {
        if (_pending is not { } pending)
            return;
        _pending = null;
        var instance = _instances[pending.Key];
        var moved = pending
            .Thens.OfType<Meaning.InState>()
            .Where(s => !s.Still)
            .Select(s => s.State)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var still = pending.Thens.OfType<Meaning.InState>().Where(s => s.Still).ToList();
        var told = pending
            .Thens.OfType<Meaning.Told>()
            .Select(t => t.Message)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var denied = pending.Thens.OfType<Meaning.Denied>().FirstOrDefault();
        // A reader's act on another's instance without the grant changes nothing and says nothing about the trigger's
        // own rule, so it is no observation: it only has to be shown refused.
        if (pending.Ungranted is { } ungranted)
        {
            if (denied is null || moved.Count > 0 || told.Count > 0)
                Fail(
                    pending.Line,
                    $"{ungranted} Without it, say the person is not allowed: 'Then ... is not allowed'."
                );
            return;
        }

        if (still.Exists(s => !string.Equals(s.State, pending.From, StringComparison.Ordinal)))
            Fail(
                pending.Line,
                $"{Name(pending.Key)} is {pending.From} when this happens, so it cannot stay {still[0].State}."
            );
        if (
            moved.Count > 1
            || (moved.Count == 1 && (still.Count > 0 || told.Count > 0 || denied is not null))
        )
        {
            Fail(
                pending.Line,
                $"The Thens after this When disagree about what it did to {Name(pending.Key)}."
            );
            return;
        }
        if (told.Count > 1)
        {
            Fail(pending.Line, "Two messages for one refusal. Say one.");
            return;
        }

        if (pending.When is Meaning.Outcome outcome)
        {
            SettleOutcome(pending, instance, outcome, moved);
            return;
        }

        SettleFired(pending, instance, moved, still, told, denied);
    }

    // An outcome of an invoked train: where it took the instance, and what it did to its context.
    private void SettleOutcome(
        Pending pending,
        Instance instance,
        Meaning.Outcome outcome,
        List<string> moved
    )
    {
        if (moved.Count != 1)
        {
            Fail(
                pending.Line,
                $"Say where '{outcome.Phrase}' takes {Name(pending.Key)}: 'Then {Name(pending.Key)} is ...'."
            );
            return;
        }
        Outcomes.Add(
            new OutcomeObservation(
                outcome.Machine,
                outcome.State,
                outcome.Phrase,
                moved[0],
                _scenario,
                pending.Line
            )
        );
        var invoke = _glossary.Machines[outcome.Machine].Invokes[outcome.State];
        var definition = invoke.Outcomes[outcome.Phrase];
        if (definition.Reduce is { } outcomeReduce)
            instance.Context = ReductionEvaluator.Apply(
                IrMachine.ReadReduction(outcomeReduce),
                instance.Context,
                invoke.Examples.GetValueOrDefault(outcome.Phrase),
                InitialContext(_glossary.Machines[outcome.Machine]),
                _glossary.Machines[outcome.Machine].ExampleReductions
            );
        instance.Enter(moved[0], _clock);
        Cascade(pending, moved[0]);
    }

    // A trigger fired: what it did, as an observation, and the instance moved or not.
    private void SettleFired(
        Pending pending,
        Instance instance,
        List<string> moved,
        List<Meaning.InState> still,
        List<string> told,
        Meaning.Denied? denied
    )
    {
        var (machine, trigger, person) = pending.When switch
        {
            Meaning.Act a => (a.Machine, a.Trigger, (string?)a.Person),
            Meaning.Happens h => (h.Machine, h.Trigger, null),
            _ => throw new InvalidOperationException(),
        };
        Result result;
        if (denied is not null)
            result = new Result.Denied(denied.Person);
        else if (moved.Count == 1)
            result = new Result.Moved(moved[0]);
        else if (still.Count > 0 || told.Count > 0)
            result = new Result.Refused(told.FirstOrDefault());
        else
        {
            Fail(
                pending.Line,
                $"Nothing after this When says what it did. Add 'Then {Name(pending.Key)} is ...'."
            );
            return;
        }
        Observations.Add(
            new Observation(
                machine,
                pending.From,
                trigger,
                pending.Context,
                pending.Input,
                person,
                person is null ? null : _people[person],
                result,
                _scenario,
                pending.Line,
                pending.Arranged
            )
            {
                Facts = pending.Facts,
            }
        );

        if (result is Result.Moved m)
        {
            if (_glossary.Machines[machine].Triggers[trigger].Reduce is { } reduce)
                instance.Context = ReductionEvaluator.Apply(
                    IrMachine.ReadReduction(reduce),
                    instance.Context,
                    pending.Input,
                    InitialContext(_glossary.Machines[machine]),
                    _glossary.Machines[machine].ExampleReductions
                );
            instance.Enter(m.To, _clock);
            Cascade(pending, m.To);
        }
        else
            Cascade(pending, entered: null);
    }

    // What the When set off in other instances: each is a policy reacting to the When's instance entering its new
    // state. A When that moved nothing sets nothing off.
    // Each instance a When's Thens show moving too was moved by a policy. Its cause is the When's instance, unless the
    // instance is another person's and a system instance moved before it in the same cascade: then the system
    // instance entering its state moved it, as a broadcast does (a baker opening the shop bakes the waiting orders).
    // The When's instance coming back was moved by the instance that moved just before, whoever owns it.
    private void Cascade(Pending pending, string? entered)
    {
        (InstanceKey Key, string Entered)? system =
            pending.Key.Owner is null && entered is not null ? (pending.Key, entered) : null;
        for (var i = 0; i < pending.Cascades.Count; i++)
        {
            var (key, to, line) = pending.Cascades[i];
            if (entered is null)
            {
                Fail(
                    line,
                    $"{Name(key)} moves here, and the When before it moved nothing, so nothing reacts to it."
                );
                continue;
            }
            var target = _instances[key];
            InstanceKey cause;
            string causeEntered;
            if (key == pending.Key)
            {
                if (i == 0 || pending.Cascades[i - 1].Key == pending.Key)
                {
                    Fail(
                        line,
                        $"{Name(key)} moves again here, and no other instance moved before it to move it."
                    );
                    continue;
                }
                (cause, causeEntered) = (pending.Cascades[i - 1].Key, pending.Cascades[i - 1].To);
            }
            else
                // A user's instance another owner's move reaches was moved by the system instance that moved last: a
                // broadcast from it.
                (cause, causeEntered) =
                    key.Owner is not null
                    && !string.Equals(key.Owner, pending.Key.Owner, StringComparison.Ordinal)
                    && system is { } moved
                        ? (moved.Key, moved.Entered)
                        : (pending.Key, entered);
            Policies.Add(
                new PolicyObservation(
                    cause.Machine,
                    cause.Owner,
                    causeEntered,
                    key.Machine,
                    key.Owner,
                    target.State.NotNull(),
                    to,
                    _scenario,
                    line
                )
            );
            target.Enter(to, _clock);
            if (key.Owner is null)
                system = (key, to);
        }
    }

    // An instance a Given names before saying it has one: set up in no state yet, with the initial context.
    private Instance InstanceAt(InstanceKey key)
    {
        if (!_instances.TryGetValue(key, out var instance))
            _instances[key] = instance = new Instance(
                state: null,
                InitialContext(_glossary.Machines[key.Machine]),
                _clock
            );
        return instance;
    }

    private string Initial(string machine) => _glossary.Machines[machine].Initial;

    private string Name(InstanceKey key) =>
        key.Owner is { } owner ? $"{owner}'s {_glossary.Machines[key.Machine].Reference}"
        : key.Key is not null ? $"{_glossary.Machines[key.Machine].Reference} {key.Said}"
        : _glossary.Machines[key.Machine].Reference;

    /// <summary>
    /// A machine's initial context: the one the glossary gives, or each field of the initial state's context at its zero
    /// (null for a nullable one, an empty string, list or record, zero, false). The replay refuses one its own schema
    /// does not accept.
    /// </summary>
    internal static JsonObject InitialContext(GlossaryMachine machine)
    {
        if (machine.InitialContext is { } given)
            return (JsonObject)given.DeepClone();
        var context = new JsonObject();
        foreach (var field in machine.ContextOf(machine.Initial))
            context[field.NotNull()["name"].NotNull().GetValue<string>()] = field["nullable"]
                .NotNull()
                .GetValue<bool>()
                ? null
                : field["type"].NotNull().GetValue<string>() switch
                {
                    "string" => JsonValue.Create(""),
                    "integer" or "number" => JsonValue.Create(0),
                    "boolean" => JsonValue.Create(value: false),
                    "array" => new JsonArray(),
                    _ => new JsonObject(),
                };
        return context;
    }
}
