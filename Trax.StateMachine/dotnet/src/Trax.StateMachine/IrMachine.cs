using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Trax.Core.Extensions;

namespace Trax.StateMachine;

/// <summary>
/// A machine built from its IR (the <c>machine.ir.json</c> a host exports) rather than from C# code: the engine a
/// client predicts with when it has the host's manifest but not the machine's assembly, as every other language's
/// client builds its machine from the IR. States and triggers are the IR's names, contexts and inputs are JSON.
/// </summary>
/// <remarks>
/// <para>It answers as <see cref="SnapshotMachine{TState,TTrigger}"/> does for the machine that exported the IR, case for
/// case: the conformance kit (<c>Trax.StateMachine/conformance/</c>) holds the two to the same codes and wire bytes.
/// Guards, reducers and validators are the IR's declarative rules, run by <see cref="RuleEvaluator"/>,
/// <see cref="ReductionEvaluator"/> and the schema validator.</para>
/// <para>A custom rule or reduction is bound by name only. Without a handler a custom guard does not hold and a custom
/// reduction keeps the context, which need not be the server's answer; <see cref="Rehydrate(string, bool)"/> with
/// <c>fromServer</c> counts a custom state requirement it has no handler for as passed, since the server checked it.</para>
/// <para>Every operation is total, as on the generic engine. Building one from an IR that is not one throws.</para>
/// </remarks>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/statemachine-api/ir-machine">SDK reference</seealso>
public sealed class IrMachine
{
    private const string GuardRejected = "A state requirement was not satisfied.";

    private static readonly ContextSchema ReceiptInput = new([
        new FieldSchema("receipt", JsonFieldType.String, Nullable: true, []),
    ]);

    private readonly IReadOnlyDictionary<string, Func<JsonObject, JsonNode?, bool>> _guards;
    private readonly IReadOnlyDictionary<string, Func<JsonObject, JsonNode?, bool>> _serverGuards;
    private readonly IReadOnlyDictionary<string, Func<JsonObject, JsonNode?, JsonObject>> _reducers;
    private readonly JsonObject? _initialContext;
    private readonly HashSet<string> _states;
    private readonly HashSet<string> _triggers;
    private readonly List<Edge> _transitions;
    private readonly Dictionary<string, ContextSchema> _inputs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Outcome> _outcomes;
    private readonly Dictionary<string, Timer> _timers;
    private readonly Dictionary<string, ContextSchema> _contexts;
    private readonly Dictionary<string, Rule> _invariants;
    private readonly HashSet<(string State, string Trigger)> _undetermined;
    private readonly HashSet<(string State, string Trigger)> _clocked;

    private sealed record Edge(
        string From,
        string Trigger,
        string To,
        Rule? Guard,
        string? GuardMessage,
        IReadOnlyList<(Rule Rule, string Message)> Checks,
        Reduction? Reduce
    );

    private sealed record Outcome(
        string State,
        string Kind,
        IReadOnlyList<Edge> Edges,
        ContextSchema Output
    );

    private sealed record Timer(
        string State,
        string Trigger,
        string Target,
        TimeSpan? After,
        string? Field,
        TimeSpan Min,
        TimeSpan Max
    );

    /// <summary>Builds the machine an IR document describes.</summary>
    /// <param name="ir">The IR, as the host exported it (its <c>differential</c> block, if any, is ignored).</param>
    /// <param name="customGuards">Handlers for the custom rules the IR names, by name. Optional.</param>
    /// <param name="customReducers">Handlers for the custom reductions the IR names, by name. Optional.</param>
    /// <exception cref="ArgumentException">The document is not an IR this engine can read.</exception>
    public IrMachine(
        JsonObject ir,
        IReadOnlyDictionary<string, Func<JsonObject, JsonNode?, bool>>? customGuards = null,
        IReadOnlyDictionary<string, Func<JsonObject, JsonNode?, JsonObject>>? customReducers = null
    )
    {
        ArgumentNullException.ThrowIfNull(ir);
        _guards =
            customGuards
            ?? new Dictionary<string, Func<JsonObject, JsonNode?, bool>>(StringComparer.Ordinal);
        _reducers =
            customReducers
            ?? new Dictionary<string, Func<JsonObject, JsonNode?, JsonObject>>(
                StringComparer.Ordinal
            );
        try
        {
            CheckDepthAndFormat(ir);
            Id = Text(ir["id"], "id");
            Version = ir["version"].NotNull().GetValue<int>();
            InitialState = Text(ir["initialState"], "initialState");
            _initialContext = ir["initialContext"] as JsonObject;
            _states = Names(ir["states"], "states");
            _triggers = Names(ir["triggers"], "triggers");
            CommittedStates = Names(ir["committedStates"], "committedStates");
            _contexts = Map(ir["context"], ReadSchema);
            _invariants = Map(ir["invariants"], ReadTimeless);
            foreach (var (trigger, schema) in Map(ir["inputs"], ReadSchema))
                _inputs[trigger] = schema;

            var transitions = (ir["transitions"] as JsonArray ?? [])
                .Select(t => t.NotNull().AsObject())
                .ToList();
            _transitions = transitions
                .Select(t => ReadEdge(t, Text(t["from"], "from"), Text(t["trigger"], "trigger")))
                .ToList();
            EffectTriggers = transitions
                .Where(t => t["effect"] is JsonObject)
                .Select(t => t["trigger"].NotNull().GetValue<string>())
                .ToHashSet(StringComparer.Ordinal);
            AddDefaultInputs();

            _outcomes = ReadOutcomes(ir);
            _timers = ReadTimers(ir);
        }
        catch (Exception ex) when (ex is not ArgumentException)
        {
            throw new ArgumentException(
                $"The document is not a machine IR this engine can read: {ex.Message}",
                nameof(ir),
                ex
            );
        }

        _serverGuards = ServerGuards();
        _undetermined = FindUndetermined();
        _clocked = _undetermined.Except(FindUndetermined(clock: true)).ToHashSet();
    }

    // Refuses an IR nested too deep, or in a format this engine does not read.
    private static void CheckDepthAndFormat(JsonObject ir)
    {
        // An IR built in memory, where no parser held it to a depth, is refused before anything recurses over it.
        if (EventPlanner.NestsTooDeep(ir))
            throw new ArgumentException(
                $"The IR nests deeper than {EventPlanner.MaxNesting} arrays and objects.",
                nameof(ir)
            );
        // A twin records the IR format it was generated for; an IR of a format this engine does not read, newer or
        // older, is refused, and so is one that names its format as anything but a number.
        if (ir.TryGetPropertyValue("irFormat", out var format))
        {
            // A format is read by its number, as the other engines read it: 1.0 is format 1, 1.5 is none.
            var number =
                format?.GetValueKind() == JsonValueKind.Number
                    ? double.Parse(format.ToJsonString(), CultureInfo.InvariantCulture)
                    : double.NaN;
            if (!double.IsInteger(number))
                throw new ArgumentException(
                    $"The IR names its format as {format?.ToJsonString() ?? "null"}, which is not a format number.",
                    nameof(ir)
                );
            if (number > IrExporter.FormatVersion || number < IrExporter.OldestFormatRead)
                throw new ArgumentException(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"The IR is in format {number}, and this engine reads formats {IrExporter.OldestFormatRead} to {IrExporter.FormatVersion}."
                    ),
                    nameof(ir)
                );
        }
    }

    private void AddDefaultInputs()
    {
        // Every trigger's input is checked against one schema before a guard reads it: the record it declares, else
        // nothing, except that an effect-bound trigger takes the receipt the effect runner hands it.
        foreach (var trigger in _triggers)
            if (!_inputs.ContainsKey(trigger))
                _inputs[trigger] = EffectTriggers.Contains(trigger)
                    ? ReceiptInput
                    : ContextSchema.Empty;
    }

    private static Dictionary<string, Outcome> ReadOutcomes(JsonObject ir)
    {
        var outcomes = new Dictionary<string, Outcome>(StringComparer.Ordinal);
        foreach (var (name, node) in ir["outcomes"] as JsonObject ?? [])
        {
            var o = node.NotNull().AsObject();
            var state = Text(o["state"], "outcomes.state");
            var kind = Text(o["outcome"], "outcomes.outcome");
            var edges = (o["edges"] as JsonArray ?? [])
                .Select(e => ReadEdge(e.NotNull().AsObject(), state, name))
                .ToList();
            var output =
                string.Equals(kind, "done", StringComparison.Ordinal)
                && o["output"] is JsonObject schema
                    ? ReadSchema(schema)
                    : ContextSchema.Empty;
            outcomes[name] = new Outcome(state, kind, edges, output);
        }
        return outcomes;
    }

    private static Dictionary<string, Timer> ReadTimers(JsonObject ir)
    {
        var timers = new Dictionary<string, Timer>(StringComparer.Ordinal);
        foreach (var node in ir["timers"] as JsonArray ?? [])
        {
            var t = node.NotNull().AsObject();
            var field = t["field"] as JsonObject;
            timers[Text(t["state"], "timers.state")] = new Timer(
                Text(t["state"], "timers.state"),
                Text(t["trigger"], "timers.trigger"),
                Text(t["target"], "timers.target"),
                t["after"] is { } after ? Duration(after) : null,
                field is null ? null : Text(field["name"], "timers.field.name"),
                field is null ? TimeSpan.Zero : Duration(field["min"]),
                field is null ? TimeSpan.Zero : Duration(field["max"])
            );
        }
        return timers;
    }

    private Dictionary<string, Func<JsonObject, JsonNode?, bool>> ServerGuards()
    {
        // On a snapshot the server sent, a custom state requirement with no handler here counts as passed.
        var trusted = new Dictionary<string, Func<JsonObject, JsonNode?, bool>>(
            _guards,
            StringComparer.Ordinal
        );
        foreach (var rule in _invariants.Values)
            TrustUnhandled(rule, trusted);
        return trusted;
    }

    // The moves an edge of which rests on what this machine lacks: a custom handler, a lookup, and, without a clock,
    // the time of the move.
    private HashSet<(string State, string Trigger)> FindUndetermined(bool clock = false) =>
        _transitions
            .Where(t =>
                NamesUnhandled(t.Guard, clock)
                || t.Checks.Any(c => NamesUnhandled(c.Rule, clock))
                || (t.Reduce is Reduction.Custom r && !_reducers.ContainsKey(r.Name))
                || NamesUnhandled(_invariants.GetValueOrDefault(t.To), clock)
            )
            .Select(t => (t.From, t.Trigger))
            .ToHashSet();

    /// <summary>The machine's id (<c>checkout</c>).</summary>
    public string Id { get; }

    /// <summary>The definition version its snapshots carry.</summary>
    public int Version { get; }

    /// <summary>The state a new instance starts in.</summary>
    public string InitialState { get; }

    /// <summary>The states marked <c>Committed()</c>: a soft autosave may not move a draft out of them.</summary>
    public IReadOnlySet<string> CommittedStates { get; }

    /// <summary>The triggers whose edge runs the machine's effect: a client sends them with no input and no prediction.</summary>
    public IReadOnlySet<string> EffectTriggers { get; }

    /// <summary>The states with a timer.</summary>
    public IReadOnlySet<string> TimedStates => _timers.Keys.ToHashSet(StringComparer.Ordinal);

    /// <summary>The snapshot a new instance begins with.</summary>
    public Snapshot CreateInitialSnapshot() =>
        new()
        {
            Machine = Id,
            Version = Version,
            State = InitialState,
            Context = InitialContext(),
        };

    /// <summary>
    /// Applies a client's trigger, as <see cref="SnapshotMachine{TState,TTrigger}.Advance(Snapshot, string, JsonNode?)"/>
    /// does: the same refusals in the same order. A rule that reads the time of the move counts as failed. Never throws.
    /// </summary>
    public AdvanceResult Advance(Snapshot snapshot, string trigger, JsonNode? input = null) =>
        Advance(snapshot, trigger, input, Facts.None);

    /// <summary>Applies a client's trigger with what its rules may read besides the context and the input. Never throws.</summary>
    public AdvanceResult Advance(Snapshot snapshot, string trigger, JsonNode? input, Facts facts)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (EventPlanner.TooDeep(snapshot, input) is { } tooDeep)
            return tooDeep;
        if (!_states.Contains(snapshot.State))
            return Rejected(RefusalCode.NoTransition, $"Unknown state '{snapshot.State}'.");
        if (_outcomes.ContainsKey(trigger))
            return Rejected(
                RefusalCode.OutcomeBound,
                "This step is completed by the outcome of its work, not by an action."
            );
        if (_timers.Values.Any(t => string.Equals(t.Trigger, trigger, StringComparison.Ordinal)))
            return Rejected(
                RefusalCode.TimerBound,
                "This step moves on by itself when its time is up, not by an action."
            );
        if (!_triggers.Contains(trigger))
            return Rejected(RefusalCode.NoTransition, $"Unknown trigger '{trigger}'.");

        var matches = _transitions
            .Where(t =>
                string.Equals(t.From, snapshot.State, StringComparison.Ordinal)
                && string.Equals(t.Trigger, trigger, StringComparison.Ordinal)
            )
            .ToList();
        if (matches.Count == 0)
            return Rejected(
                RefusalCode.NoTransition,
                $"No transition from '{snapshot.State}' on '{trigger}'."
            );
        if (SchemaValidator.ValidateInput(_inputs[trigger], input) is { } inputProblem)
            return Rejected(RefusalCode.InvalidInput, inputProblem);

        return Guarded(() =>
        {
            // The first edge whose conditions all hold is taken; each condition is evaluated once, so a refusal says
            // the first refused edge's message without asking a guard again.
            Edge? chosen = null;
            string? message = null;
            foreach (var t in matches)
            {
                var (failed, said) = Failure(t, snapshot.Context, input, facts);
                if (!failed)
                {
                    chosen = t;
                    break;
                }
                message ??= said;
            }
            if (chosen is null)
                return Rejected(
                    RefusalCode.GuardFailed,
                    message
                        ?? $"A transition from '{snapshot.State}' on '{trigger}' exists but its guard rejected the input."
                );
            return Enter(chosen.To, Reduce(chosen.Reduce, snapshot.Context, input));
        });
    }

    /// <summary>
    /// Applies an invoked train's outcome named by its trigger (<c>Fetching.done</c>) with the train's output as
    /// <paramref name="input"/>: the first edge whose guard holds for the output is taken. The server applies outcomes;
    /// a client uses this only to replay one. Never throws.
    /// </summary>
    public AdvanceResult ApplyOutcome(Snapshot snapshot, string trigger, JsonNode? input = null) =>
        ApplyOutcome(snapshot, trigger, input, Facts.None);

    /// <summary>Applies an invoked train's outcome with what its rules may read besides the context and the output. Never throws.</summary>
    public AdvanceResult ApplyOutcome(
        Snapshot snapshot,
        string trigger,
        JsonNode? input,
        Facts facts
    )
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (EventPlanner.TooDeep(snapshot, input) is { } tooDeep)
            return tooDeep;
        if (!OutcomeTriggers.TryParse(trigger, out var triggerState, out _))
            return Rejected(RefusalCode.NoTransition, $"Unknown trigger '{trigger}'.");
        if (!_states.Contains(snapshot.State))
            return Rejected(RefusalCode.NoTransition, $"Unknown state '{snapshot.State}'.");
        if (!string.Equals(triggerState, snapshot.State, StringComparison.Ordinal))
            return Rejected(
                RefusalCode.NoTransition,
                $"No transition from '{snapshot.State}' on '{trigger}'."
            );
        if (!_outcomes.TryGetValue(trigger, out var outcome))
            return Rejected(
                RefusalCode.NoTransition,
                $"No transition from '{snapshot.State}' on '{trigger}': the state invokes no train."
            );
        if (SchemaValidator.ValidateInput(outcome.Output, input) is { } outputProblem)
            return Rejected(RefusalCode.InvalidInput, outputProblem);

        return Guarded(() =>
        {
            var chosen = outcome.Edges.FirstOrDefault(e =>
                Passes(e.Guard, snapshot.Context, input, facts)
            );
            if (chosen is null)
                return Rejected(
                    RefusalCode.NoTransition,
                    $"No OnDone edge from '{snapshot.State}' accepts the train's output."
                );
            return Enter(chosen.To, Reduce(chosen.Reduce, snapshot.Context, input));
        });
    }

    /// <summary>
    /// Fires the timer of the state the snapshot is in (<c>Review.after</c>), carrying the context to the timer's target.
    /// The server fires timers; a client uses this only to replay one. Never throws.
    /// </summary>
    public AdvanceResult ApplyTimer(Snapshot snapshot, string trigger)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (EventPlanner.TooDeep(snapshot, input: null) is { } tooDeep)
            return tooDeep;
        if (!_states.Contains(snapshot.State))
            return Rejected(RefusalCode.NoTransition, $"Unknown state '{snapshot.State}'.");
        if (
            !_timers.TryGetValue(snapshot.State, out var timer)
            || !string.Equals(timer.Trigger, trigger, StringComparison.Ordinal)
        )
            return Rejected(
                RefusalCode.NoTransition,
                $"No timer fires from '{snapshot.State}' on '{trigger}'."
            );
        return Guarded(() => Enter(timer.Target, (JsonObject)snapshot.Context.DeepClone()));
    }

    /// <summary>Reads stored or sent JSON as a snapshot of this machine, as the generic engine does. Never throws.</summary>
    public RehydrationResult Rehydrate(string json) => Rehydrate(json, fromServer: false);

    /// <summary>
    /// Reads JSON as a snapshot of this machine. With <paramref name="fromServer"/>, a custom state requirement this
    /// machine has no handler for counts as passed: the server applied the transition and checked it. Never throws.
    /// </summary>
    public RehydrationResult Rehydrate(string json, bool fromServer)
    {
        try
        {
            return RehydrateCore(json, fromServer ? _serverGuards : _guards);
        }
        catch (Exception ex)
        {
            return new RehydrationResult.Error(
                RefusalCode.Malformed,
                "The snapshot could not be read."
            )
            {
                Exception = ex,
            };
        }
    }

    /// <summary>The snapshot as canonical wire (RFC 8785), byte for byte what every engine writes.</summary>
    public string Serialize(Snapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return CanonicalJson.SerializeSnapshot(
            snapshot.Machine,
            snapshot.Version,
            snapshot.State,
            snapshot.Context
        );
    }

    /// <summary>Whether a client's <paramref name="trigger"/> fires from the snapshot with <paramref name="input"/>. Never throws.</summary>
    public bool CanFire(Snapshot snapshot, string trigger, JsonNode? input = null) =>
        CanFire(snapshot, trigger, input, Facts.None);

    /// <summary>Whether a client's <paramref name="trigger"/> fires, with what its rules may read besides the context and the input. Never throws.</summary>
    public bool CanFire(Snapshot snapshot, string trigger, JsonNode? input, Facts facts)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!_states.Contains(snapshot.State) || !_triggers.Contains(trigger))
            return false;
        if (SchemaValidator.ValidateInput(_inputs[trigger], input) is not null)
            return false;
        try
        {
            return _transitions.Exists(t =>
                string.Equals(t.From, snapshot.State, StringComparison.Ordinal)
                && string.Equals(t.Trigger, trigger, StringComparison.Ordinal)
                && Passes(t, snapshot.Context, input, facts)
            );
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>The distinct client triggers with an edge out of the snapshot's state. Never throws.</summary>
    public IReadOnlyList<string> AvailableTriggers(Snapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return _transitions
            .Where(t => string.Equals(t.From, snapshot.State, StringComparison.Ordinal))
            .Select(t => t.Trigger)
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// Finds the events that take <paramref name="snapshot"/> to the state <paramref name="target"/> with the page's
    /// fields applied: what a client sends to bring the server to where a page that ran ahead of it is. Breadth first,
    /// trying the fields event and then <paramref name="navigation"/> in the order given from each snapshot, so every
    /// engine answers the same plan. An edge that rests on a custom rule this machine holds no handler for is not tried,
    /// and answers <see cref="PlanResult.Undetermined"/> when nothing else reaches the target. Never throws.
    /// </summary>
    /// <param name="snapshot">Where the server is.</param>
    /// <param name="target">The state the page is in.</param>
    /// <param name="fields">The event that writes the page's fields, or null when there is none.</param>
    /// <param name="navigation">The triggers, without input, that move between states.</param>
    /// <param name="maxDepth">The longest plan to look for; twice the machine's states when null.</param>
    public PlanResult Plan(
        Snapshot snapshot,
        string target,
        PlannedEvent? fields,
        IReadOnlyList<string> navigation,
        int? maxDepth = null
    ) =>
        EventPlanner.Plan(
            new PlanGraph(
                _states.Count,
                _states.Contains,
                Navigable,
                Determines,
                Advance,
                Serialize
            ),
            snapshot,
            target,
            fields,
            navigation,
            maxDepth
        );

    // Whether every edge out of `state` on `trigger` can be evaluated here: none rests on a custom guard, a custom
    // reduction, or a custom requirement of the state it enters, that this machine holds no handler for. A client sends
    // an event on such an edge with no prediction.
    internal bool Determines(string state, string trigger) =>
        !_undetermined.Contains((state, trigger));

    // A trigger a client may move with: one a transition fires on, not bound to the effect, an outcome or a timer. A
    // trigger the IR declares and no transition uses is not one, as in the other engines.
    private bool Navigable(string trigger) =>
        _transitions.Exists(t => string.Equals(t.Trigger, trigger, StringComparison.Ordinal))
        && !EffectTriggers.Contains(trigger)
        && !_outcomes.ContainsKey(trigger)
        && !_timers.Values.Any(t => string.Equals(t.Trigger, trigger, StringComparison.Ordinal));

    private bool NamesUnhandled(Rule? rule, bool clock) =>
        rule switch
        {
            Rule.Custom c => !_guards.ContainsKey(c.Name),
            Rule.All a => a.Rules.Any(r => NamesUnhandled(r, clock)),
            Rule.Any a => a.Rules.Any(r => NamesUnhandled(r, clock)),
            // A plan has no time of the move, and no lookup, to read; a client's clock gives it the time.
            _ => clock ? Rules.LookupNames(rule).Any() : Rules.ReadsFacts(rule),
        };

    /// <summary>
    /// Whether every edge out of <paramref name="state"/> on <paramref name="trigger"/> that rests on what this machine
    /// lacks rests on the time of the move alone, and one does: a client with a clock predicts it with the clock, to
    /// show, and sends no prediction, since the server decides with its own.
    /// </summary>
    internal bool Clocked(string state, string trigger) => _clocked.Contains((state, trigger));

    // ── The engine ─────────────────────────────────────────────────────────────────────────────

    private RehydrationResult RehydrateCore(
        string json,
        IReadOnlyDictionary<string, Func<JsonObject, JsonNode?, bool>> guards
    )
    {
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            return new RehydrationResult.Error(RefusalCode.Malformed, "Input is not valid JSON.");
        }
        if (node is not JsonObject obj)
            return new RehydrationResult.Error(
                RefusalCode.Malformed,
                "Snapshot must be a JSON object."
            );

        var machine = AsString(obj["machine"]);
        var state = AsString(obj["state"]);
        var version = AsInt(obj["version"]);
        if (
            machine is null
            || state is null
            || version is null
            || obj["context"] is not JsonObject context
        )
            return new RehydrationResult.Error(
                RefusalCode.Malformed,
                "Snapshot is missing required fields (machine, version, state, context)."
            );
        if (RefuseMachineOrVersion(machine, version.Value) is { } refused)
            return refused;
        if (!_states.Contains(state))
            return new RehydrationResult.Error(
                RefusalCode.UnknownState,
                $"Unknown state '{state}'."
            );

        var copy = (JsonObject)context.DeepClone();
        if (StorableJson.Problem(copy) is { } unstorable)
            return new RehydrationResult.Error(RefusalCode.Malformed, unstorable);
        if (ValidateContext(state, copy, guards) is { } contextError)
            return new RehydrationResult.Error(RefusalCode.InvalidContext, contextError);

        return new RehydrationResult.Ok(
            new Snapshot
            {
                Machine = machine,
                Version = Version,
                State = state,
                Context = copy,
            }
        );
    }

    // A snapshot of another machine, or of another version, is refused.
    private RehydrationResult.Error? RefuseMachineOrVersion(string machine, int version)
    {
        if (!string.Equals(machine, Id, StringComparison.Ordinal))
            return new RehydrationResult.Error(
                RefusalCode.UnknownMachine,
                $"Snapshot machine '{machine}' does not match '{Id}'."
            );
        // An IR carries no migrations, so a snapshot of another version is refused rather than misread.
        if (version > Version)
            return new RehydrationResult.Error(
                RefusalCode.VersionMismatch,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Snapshot version {version} is newer than definition version {Version}."
                )
            );
        if (version < Version)
            return new RehydrationResult.Error(
                RefusalCode.VersionMismatch,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"No migration from version {version} to {Version}."
                )
            );
        return null;
    }

    // The successor of a transition into `state`: the target's timer reads its duration first, so a duration the context
    // does not hold is refused as input before the context is validated; then the target's validator.
    private AdvanceResult Enter(string state, JsonObject context)
    {
        // A custom reduction's context is checked before anything recurses over it, as the other engines check it.
        if (EventPlanner.NestsTooDeep(context))
            return Rejected(
                RefusalCode.InvalidContext,
                $"The context nests deeper than {EventPlanner.MaxNesting} arrays and objects."
            );
        if (TimerProblem(state, context) is { } timerProblem)
            return Rejected(RefusalCode.InvalidInput, timerProblem);
        if (ValidateContext(state, context, _guards) is { } contextError)
            return Rejected(RefusalCode.InvalidContext, contextError);
        return new AdvanceResult.Transitioned(
            new Snapshot
            {
                Machine = Id,
                Version = Version,
                State = state,
                Context = context,
            }
        );
    }

    private string? TimerProblem(string state, JsonObject context)
    {
        if (!_timers.TryGetValue(state, out var timer) || timer.After is not null)
            return null;
        if (
            context[timer.Field.NotNull()] is not JsonValue value
            || value.GetValueKind() != JsonValueKind.String
            || !IsoDuration.TryParse(value.GetValue<string>(), out var duration)
        )
            return $"The timer of {state} reads '{timer.Field}', which must hold an ISO-8601 duration such as \"PT5M\".";
        if (duration < timer.Min || duration > timer.Max)
            return $"The timer of {state} waits {IsoDuration.Format(duration)}, outside its bounds of "
                + $"{IsoDuration.Format(timer.Min)} to {IsoDuration.Format(timer.Max)}.";
        return null;
    }

    private string? ValidateContext(
        string state,
        JsonObject context,
        IReadOnlyDictionary<string, Func<JsonObject, JsonNode?, bool>> guards
    )
    {
        if (
            _contexts.TryGetValue(state, out var schema)
            && SchemaValidator.Validate(schema, context) is { } error
        )
            return error;
        if (
            _invariants.TryGetValue(state, out var invariant)
            && !RuleEvaluator.Evaluate(invariant, context, input: null, guards)
        )
            return GuardRejected;
        return null;
    }

    private bool Passes(Rule? guard, JsonObject context, JsonNode? input, Facts facts) =>
        guard is null || RuleEvaluator.Evaluate(guard, context, input, _guards, facts);

    // An edge is taken when its guard and every one of its checks hold.
    private bool Passes(Edge edge, JsonObject context, JsonNode? input, Facts facts) =>
        !Failure(edge, context, input, facts).Failed;

    // Whether the edge's guard or a check fails, and what the refusal then says: the guard's message when the guard
    // failed, else the failing check's. Stops at the first failure.
    private (bool Failed, string? Message) Failure(
        Edge edge,
        JsonObject context,
        JsonNode? input,
        Facts facts
    )
    {
        if (!Passes(edge.Guard, context, input, facts))
            return (true, edge.GuardMessage);
        foreach (var (rule, message) in edge.Checks)
            if (!Passes(rule, context, input, facts))
                return (true, message);
        return (false, null);
    }

    private JsonObject Reduce(Reduction? reduction, JsonObject context, JsonNode? input) =>
        reduction is null
            ? (JsonObject)context.DeepClone()
            : ReductionEvaluator.Apply(reduction, context, input, InitialContext(), _reducers);

    // The IR's initial context, or one derived from the initial state's schema when it carries none.
    private JsonObject InitialContext()
    {
        if (_initialContext is not null)
            return (JsonObject)_initialContext.DeepClone();
        var context = new JsonObject();
        foreach (var field in _contexts.GetValueOrDefault(InitialState)?.Fields ?? [])
            context[field.Name] = field.Nullable
                ? null
                : field.Type switch
                {
                    JsonFieldType.Array => new JsonArray(),
                    JsonFieldType.Number or JsonFieldType.Integer => 0,
                    JsonFieldType.Boolean => false,
                    JsonFieldType.String => field.Enum?.FirstOrDefault() ?? "",
                    _ => new JsonObject(),
                };
        return context;
    }

    private static AdvanceResult Guarded(Func<AdvanceResult> step)
    {
        try
        {
            return step();
        }
        catch (Exception ex)
        {
            return new AdvanceResult.Rejected(
                RefusalCode.InternalError,
                "The transition failed with an unexpected error."
            )
            {
                Exception = ex,
            };
        }
    }

    private static AdvanceResult Rejected(RefusalCode code, string detail) =>
        new AdvanceResult.Rejected(code, detail);

    private static void TrustUnhandled(
        Rule rule,
        Dictionary<string, Func<JsonObject, JsonNode?, bool>> guards
    )
    {
        switch (rule)
        {
            case Rule.Custom c:
                guards.TryAdd(c.Name, (_, _) => true);
                break;
            case Rule.All a:
                foreach (var r in a.Rules)
                    TrustUnhandled(r, guards);
                break;
            case Rule.Any a:
                foreach (var r in a.Rules)
                    TrustUnhandled(r, guards);
                break;
        }
    }

    // ── Reading the IR ─────────────────────────────────────────────────────────────────────────

    private static Edge ReadEdge(JsonObject t, string from, string trigger)
    {
        // A check follows a guard with a message: written any other way, the C# builder would read the first check as
        // the guard, and the machine would export a different IR than it was built from.
        if (t["checks"] is not null && (t["guard"] is null || t["guardMessage"] is null))
            throw new InvalidOperationException(
                $"The transition {from} --{trigger}--> has checks but no guard and guardMessage before them."
            );
        if (t["checks"] is JsonArray { Count: 0 })
            throw new InvalidOperationException(
                $"The transition {from} --{trigger}--> has an empty checks list."
            );
        return new(
            from,
            trigger,
            Text(t["to"], "to"),
            t["guard"] is JsonObject guard ? ReadRule(guard) : null,
            t["guardMessage"] is JsonValue message ? message.GetValue<string>() : null,
            t["checks"] is JsonArray checks
                ? checks
                    .Select(c =>
                    {
                        var check = c.NotNull().AsObject();
                        return (
                            ReadRule(check["rule"].NotNull().AsObject()),
                            Text(check["message"], "message")
                        );
                    })
                    .ToList()
                : [],
            t["reduce"] is JsonObject reduce ? ReadReduction(reduce) : null
        );
    }

    private static Dictionary<string, T> Map<T>(JsonNode? node, Func<JsonObject, T> read)
    {
        var map = new Dictionary<string, T>(StringComparer.Ordinal);
        foreach (var (key, value) in node as JsonObject ?? [])
            map[key] = read(value.NotNull().AsObject());
        return map;
    }

    private static HashSet<string> Names(JsonNode? node, string what) =>
        (node as JsonArray ?? throw new FormatException($"'{what}' is not a list."))
            .Select(n => Text(n, what))
            .ToHashSet(StringComparer.Ordinal);

    private static string Text(JsonNode? node, string what) =>
        node is JsonValue value && value.TryGetValue<string>(out var text)
            ? text
            : throw new FormatException($"'{what}' is not a string.");

    // Names an engine that keeps a context as a plain object cannot hold as a field: assigning one would reach the
    // object's prototype rather than a member. Every engine refuses them, in any segment of a path, so the three agree.
    private static readonly HashSet<string> PrototypeNames = new(StringComparer.Ordinal)
    {
        "__proto__",
        "constructor",
        "prototype",
    };

    private static string FieldName(JsonNode? node, string what)
    {
        var name = Text(node, what);
        if (name.Split('.').Any(PrototypeNames.Contains))
            throw new FormatException($"'{name}' is not a field name any engine holds.");
        return name;
    }

    private static TimeSpan Duration(JsonNode? node) =>
        IsoDuration.TryParse(Text(node, "duration"), out var duration)
            ? duration
            : throw new FormatException($"'{node}' is not an ISO-8601 duration.");

    internal static ContextSchema ReadSchema(JsonObject schema) =>
        new(ReadFields(schema["fields"] as JsonArray ?? []));

    private static List<FieldSchema> ReadFields(JsonArray fields) =>
        fields
            .Select(f =>
                ReadField(f.NotNull().AsObject(), FieldName(f.NotNull()["name"], "field name"))
            )
            .ToList();

    private static FieldSchema ReadField(JsonObject f, string name) =>
        new FieldSchema(
            name,
            FieldType(Text(f["type"], "type")),
            f["nullable"]?.GetValue<bool>() ?? false,
            (f["constraints"] as JsonArray ?? [])
                .Select(c => ReadTimeless(c.NotNull().AsObject()))
                .ToList()
        )
        {
            Minimum = f["minimum"]?.GetValue<double>(),
            Maximum = f["maximum"]?.GetValue<double>(),
            Enum = (f["enum"] as JsonArray)?.Select(n => Text(n, "enum")).ToList(),
            EnumExact = (f["enumExact"] as JsonArray)?.Select(n => Text(n, "enumExact")).ToList(),
            Format = f["format"] is JsonValue format ? format.GetValue<string>() : null,
            Fields = f["fields"] is JsonArray nested ? ReadFields(nested) : null,
            Values = f["values"] is JsonObject values ? ReadField(values, "") : null,
            Keys = f["keys"] is JsonObject keys ? ReadField(keys, "") : null,
        };

    internal static Rule ReadRule(JsonObject r)
    {
        var kind = Text(r["rule"], "rule");
        switch (kind)
        {
            case "all":
                return new Rule.All(ReadRules(r["rules"]));
            case "any":
                return new Rule.Any(ReadRules(r["rules"]));
            case "custom":
                return new Rule.Custom(Text(r["name"], "name"));
        }
        var source = Text(r["source"], "source") switch
        {
            "context" => RuleSource.Context,
            "input" => RuleSource.Input,
            "lookup" => RuleSource.Lookup,
            var other => throw new FormatException($"'{other}' is not a rule source."),
        };
        var field = FieldName(r["field"], "field");
        return kind switch
        {
            "present" => new Rule.Present(source, field),
            "absent" => new Rule.Absent(source, field),
            "nonEmpty" => new Rule.NonEmpty(source, field),
            "ofType" => new Rule.OfType(source, field, FieldType(Text(r["type"], "type"))),
            "oneOf" => new Rule.OneOf(
                source,
                field,
                (r["values"] as JsonArray ?? []).Select(v => Text(v, "values")).ToList()
            ),
            "compare" => new Rule.Compare(
                source,
                field,
                Op(r["op"]),
                r["value"].NotNull().GetValue<double>()
            ),
            "count" => new Rule.Count(
                source,
                field,
                Op(r["op"]),
                r["value"].NotNull().GetValue<int>()
            ),
            "length" => new Rule.Length(
                source,
                field,
                Op(r["op"]),
                r["value"].NotNull().GetValue<int>()
            ),
            "boolEquals" => new Rule.BoolEquals(
                source,
                field,
                r["value"].NotNull().GetValue<bool>()
            ),
            "arrayOf" => new Rule.ArrayOf(source, field, FieldType(Text(r["type"], "type"))),
            "age" => ReadAge(source, field, r),
            _ => throw new FormatException($"'{kind}' is not a rule."),
        };
    }

    // A rule that must hold whatever the move: a state's requirement or a field's constraint, which a stored snapshot
    // is read against long after its move, so it may not read the time of one or a value looked up for one.
    private static Rule ReadTimeless(JsonObject r)
    {
        var rule = ReadRule(r);
        return Rules.ReadsFacts(rule)
            ? throw new FormatException(
                "A state's requirement or a field's constraint compares an age or reads a lookup, which belong to one "
                    + "move; it holds at any time, so it may not."
            )
            : rule;
    }

    // An age compared with a duration of days, hours, minutes and seconds: a month or a year has no fixed length.
    private static Rule.Age ReadAge(RuleSource source, string field, JsonObject r)
    {
        var text = Text(r["value"], "value");
        return IsoDuration.TryParse(text, out var duration)
            ? new Rule.Age(source, field, Op(r["op"]), duration)
            : throw new FormatException(
                $"An age is compared with '{text}', which is not a duration of days, hours, minutes and seconds."
            );
    }

    private static List<Rule> ReadRules(JsonNode? node) =>
        (node as JsonArray ?? []).Select(r => ReadRule(r.NotNull().AsObject())).ToList();

    internal static Reduction ReadReduction(JsonObject r) =>
        Text(r["reduce"], "reduce") switch
        {
            "keep" => new Reduction.Keep(),
            "clear" => new Reduction.Clear(),
            "reset" => new Reduction.Reset(),
            "custom" => new Reduction.Custom(Text(r["name"], "name")),
            "set" => new Reduction.Set(
                (r["steps"] as JsonArray ?? [])
                    .Select(s => new SetStep(
                        FieldName(s.NotNull()["field"], "field"),
                        ReadSource(s["value"].NotNull().AsObject())
                    ))
                    .ToList()
            ),
            var other => throw new FormatException($"'{other}' is not a reduction."),
        };

    private static ValueSource ReadSource(JsonObject value) =>
        value.ContainsKey("input")
            ? new ValueSource.FromInput(FieldName(value["input"], "input"))
            : new ValueSource.Constant(value["const"]?.DeepClone());

    private static JsonFieldType FieldType(string type) =>
        type switch
        {
            "string" => JsonFieldType.String,
            "number" => JsonFieldType.Number,
            "integer" => JsonFieldType.Integer,
            "boolean" => JsonFieldType.Boolean,
            "array" => JsonFieldType.Array,
            "object" => JsonFieldType.Object,
            _ => throw new FormatException($"'{type}' is not a field type."),
        };

    private static CompareOp Op(JsonNode? node) =>
        Text(node, "op") switch
        {
            "gt" => CompareOp.GreaterThan,
            "gte" => CompareOp.GreaterOrEqual,
            "lt" => CompareOp.LessThan,
            "lte" => CompareOp.LessOrEqual,
            "eq" => CompareOp.EqualTo,
            var other => throw new FormatException($"'{other}' is not a comparison."),
        };

    private static string? AsString(JsonNode? node) =>
        node?.GetValueKind() == JsonValueKind.String ? node.GetValue<string>() : null;

    // Any integral JSON number, as the generic engine and the TypeScript twin read a version.
    private static int? AsInt(JsonNode? node)
    {
        if (
            node?.GetValueKind() != JsonValueKind.Number
            || !node.AsValue().TryGetValue<double>(out var d)
        )
            return null;
        if (!double.IsInteger(d) || d < int.MinValue || d > int.MaxValue)
            return null;
        return (int)d;
    }
}
