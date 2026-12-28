using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Trax.Core.Extensions;
using Trax.Effect.Attributes;
using Trax.StateMachine.Features;
using Trax.StateMachine.Persistence.Decisions;

namespace Trax.StateMachine.Persistence.FromIr;

/// <summary>
/// Everything one machine's <see cref="IrServedMachine{TState,TTrigger}.Configure"/> replays: the IR, its entry in the
/// host file, the types emitted for it and the trains its invoking states run. The IR is read here with the engine's own
/// readers (<see cref="IrMachine.ReadSchema"/>, <see cref="IrMachine.ReadRule"/>, <see cref="IrMachine.ReadReduction"/>),
/// so it is parsed one way.
/// </summary>
internal sealed class IrReplay(
    JsonObject ir,
    HostMachine host,
    IrTypes types,
    IReadOnlyDictionary<string, Type> trains,
    string? corpus
)
{
    private static readonly JsonSerializerOptions TrainInputJson = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = false,
        RespectRequiredConstructorParameters = false,
    };

    internal string? Corpus => corpus;

    /// <summary>
    /// Why <paramref name="key"/> is not a key of one of the machine's instances: a keyed system machine's key has one
    /// part per <c>keyedBy</c> name, and a system machine at a fixed key has that one instance. Null otherwise.
    /// </summary>
    internal string? KeyProblem(MachineKey key)
    {
        if (host.KeyedBy is { } parts)
            return key.Parts.Count == parts.Count
                ? null
                : $"is keyed by {string.Join(", ", parts)}, {parts.Count} part{(parts.Count == 1 ? "" : "s")}, "
                    + $"and the key has {key.Parts.Count}";
        if (host.SystemKey is { } systemKey)
        {
            var fixedKey = SystemInstanceStarter.KeyOf(systemKey);
            return key.Equals(fixedKey) ? null : $"has one instance, at {fixedKey}";
        }
        return null;
    }

    /// <summary>The effects, custom rules, reductions and migrations the host entry binds, by what the IR names them.</summary>
    internal IrHandlers Handlers { get; init; } = IrHandlers.None;

    internal void Configure<TState, TTrigger>(IMachineBuilder<TState, TTrigger> m)
        where TState : struct, Enum
        where TTrigger : struct, Enum
    {
        var initialContext = (JsonObject)ir["initialContext"].NotNull().DeepClone();
        m.Id(ir["id"].NotNull().GetValue<string>())
            .Version(ir["version"].NotNull().GetValue<int>())
            .StartsAt(
                State<TState>(ir["initialState"]),
                () => (JsonObject)initialContext.DeepClone()
            );
        if (host.IsSystem)
            m.SystemOwned();
        foreach (var (from, migration) in Handlers.Migrations)
            m.MigrateFrom(from, migration.Migrate);
        foreach (var (name, rule) in Handlers.Rules)
            m.CustomGuard(name, rule.Holds);
        foreach (var (name, reduction) in Handlers.Reductions)
            m.CustomReducer(name, reduction.Reduce);
        foreach (var (name, lookup) in Handlers.Lookups)
            m.Lookup(name, lookup);
        foreach (var (name, from) in Handlers.LookupParameters)
            ((IIrMachineBuilder<TState, TTrigger>)m).LookupFrom(name, from);
        // A trigger only the server fires (a policy's) is never served to a client.
        foreach (var (trigger, access) in host.Triggers)
            if (access.IsServer && Enum.TryParse<TTrigger>(trigger, out var serverOnly))
                ((IIrMachineBuilder<TState, TTrigger>)m).ServerOnly(serverOnly);

        foreach (var (state, schema) in ir["context"].NotNull().AsObject())
            ((IIrStateBuilder<TState, TTrigger>)m.In(State<TState>(state))).Context(
                types.Contexts[state],
                IrMachine.ReadSchema(schema.NotNull().AsObject())
            );
        foreach (var state in ir["committedStates"].NotNull().AsArray())
            m.In(State<TState>(state)).Committed();
        foreach (var (state, rule) in ir["invariants"] as JsonObject ?? [])
            m.In(State<TState>(state)).Requires(IrMachine.ReadRule(rule.NotNull().AsObject()));

        ConfigureTransitions(m);

        ConfigureOutcomes(m);
        ConfigureTimers(m);
        ConfigureAccess(m);
        if (ir["differential"] is JsonObject differential)
            m.Differential(d => ConfigureDifferential(d, differential));
    }

    private void ConfigureTransitions<TState, TTrigger>(IMachineBuilder<TState, TTrigger> m)
        where TState : struct, Enum
        where TTrigger : struct, Enum
    {
        var inputs = ir["inputs"].NotNull().AsObject();
        foreach (var node in ir["transitions"].NotNull().AsArray())
        {
            var edge = node.NotNull().AsObject();
            var trigger = edge["trigger"].NotNull().GetValue<string>();
            var t = m.In(State<TState>(edge["from"])).On(Enum.Parse<TTrigger>(trigger));
            if (inputs[trigger] is JsonObject schema)
                ((IIrTransitionBuilder<TState, TTrigger>)t).WithInput(
                    types.Inputs[trigger],
                    IrMachine.ReadSchema(schema)
                );
            if (edge["guard"] is JsonObject guard)
                t.When(IrMachine.ReadRule(guard));
            if (edge["guardMessage"] is { } message)
                t.Because(message.GetValue<string>());
            foreach (var check in edge["checks"] as JsonArray ?? [])
                t.When(IrMachine.ReadRule(check.NotNull()["rule"].NotNull().AsObject()))
                    .Because(check.NotNull()["message"].NotNull().GetValue<string>());
            if (edge["reduce"] is JsonObject reduce)
                t.Reduce(IrMachine.ReadReduction(reduce));
            if (host.Triggers.TryGetValue(trigger, out var access) && access.Client is { } rule)
                Apply(t, rule);
            if (edge["effect"] is JsonObject effect)
                typeof(ITransitionBuilder<TState, TTrigger>)
                    .GetMethod(nameof(ITransitionBuilder<TState, TTrigger>.RunsOnce))
                    .NotNull()
                    .MakeGenericMethod(Handlers.Effects[trigger])
                    .Invoke(t, [effect["keyPrefix"].NotNull().GetValue<string>()]);
            t.To(State<TState>(edge["to"]));
        }
    }

    // Each invoking state runs the train the host file names for it, given the context fields it maps, and routes each
    // outcome's edges in the IR's order, which is the order they are tried in.
    private void ConfigureOutcomes<TState, TTrigger>(IMachineBuilder<TState, TTrigger> m)
        where TState : struct, Enum
        where TTrigger : struct, Enum
    {
        var byState = (ir["outcomes"] as JsonObject ?? [])
            .Select(o => o.Value.NotNull().AsObject())
            .GroupBy(o => o["state"].NotNull().GetValue<string>(), StringComparer.Ordinal);
        foreach (var outcomes in byState)
        {
            var invoke = host.Invokes[outcomes.Key];
            var state = (IIrStateBuilder<TState, TTrigger>)m.In(State<TState>(outcomes.Key));
            var builder = invoke.Spawns is { } child
                ? state.SpawnsMachine(child, invoke.ChildId.NotNull(), OutputOf(outcomes))
                : InvokeBuilder(m, outcomes.Key, invoke);
            foreach (var outcome in outcomes)
                Route(builder, outcome);
        }
        foreach (var (state, kind) in host.Ends)
            if (string.Equals(kind, "done", StringComparison.Ordinal))
                m.In(State<TState>(state)).Ends();
            else
                m.In(State<TState>(state)).Fails();
    }

    // The fields of a spawned child's context its parent reads when it ends: the done outcome's output.
    private static ContextSchema OutputOf(IEnumerable<JsonObject> outcomes) =>
        outcomes.FirstOrDefault(o => o["output"] is JsonObject)?["output"] is JsonObject output
            ? IrMachine.ReadSchema(output)
            : ContextSchema.Empty;

    // The state's train, with its input mapped from the context (or the decision it asks), as the host file gives it.
    private IInvokeBuilder<TState, TTrigger> InvokeBuilder<TState, TTrigger>(
        IMachineBuilder<TState, TTrigger> m,
        string state,
        HostInvoke invoke
    )
        where TState : struct, Enum
        where TTrigger : struct, Enum
    {
        var train = trains[state];
        var (input, output) = IrMachines.TrainTypes(train);
        var mapper = invoke.Decision is { } decision
            ? (object)AskingOf(host.Id, state, decision)
            : typeof(IrReplay)
                .GetMethod(nameof(InputOf), BindingFlags.NonPublic | BindingFlags.Static)
                .NotNull()
                .MakeGenericMethod(input)
                .Invoke(null, [invoke.Input])
                .NotNull();
        var invokes = typeof(IIrStateBuilder<TState, TTrigger>)
            .GetMethod(nameof(IIrStateBuilder<TState, TTrigger>.InvokesAsOwner))
            .NotNull()
            .MakeGenericMethod(train, input, output);
        return (IInvokeBuilder<TState, TTrigger>)
            invokes
                .Invoke((IIrStateBuilder<TState, TTrigger>)m.In(State<TState>(state)), [mapper])
                .NotNull();
    }

    // Each edge of one outcome of the state's invoke or spawn.
    private static void Route<TState, TTrigger>(
        IInvokeBuilder<TState, TTrigger> builder,
        JsonObject outcome
    )
        where TState : struct, Enum
        where TTrigger : struct, Enum
    {
        foreach (var node in outcome["edges"].NotNull().AsArray())
        {
            var edge = node.NotNull().AsObject();
            var to = State<TState>(edge["to"]);
            var reduce = edge["reduce"] is JsonObject r ? IrMachine.ReadReduction(r) : null;
            switch (outcome["outcome"].NotNull().GetValue<string>())
            {
                case "done":
                    builder.OnDone(
                        to,
                        edge["guard"] is JsonObject g ? IrMachine.ReadRule(g) : null,
                        reduce
                    );
                    break;
                case "failed":
                    builder.OnFailed(to, reduce);
                    break;
                default:
                    builder.OnCancelled(to, reduce);
                    break;
            }
        }
    }

    // The train's input, from the context fields the host file maps onto its fields. A field mapped from $owner is
    // given the instance owner's user key, which only the server holds: it is in no context, so no client writes it.
    // A system instance has no owner, and the host file refuses $owner on one; an input that still asks for it is
    // refused here rather than given an empty subject.
    private static Func<JsonObject, string?, TInput> InputOf<TInput>(
        IReadOnlyDictionary<string, string> mapping
    ) =>
        (context, owner) =>
        {
            var input = new JsonObject();
            foreach (var (field, from) in mapping)
                input[field] = string.Equals(from, HostInvoke.Owner, StringComparison.Ordinal)
                    ? JsonValue.Create(
                        owner
                            ?? throw new InvalidOperationException(
                                $"The train input field '{field}' is mapped from {HostInvoke.Owner}, and the "
                                    + "instance has no owner."
                            )
                    )
                    : context[from]?.DeepClone();
            return input.Deserialize<TInput>(TrainInputJson).NotNull();
        };

    // The input of the train that asks a decision: which machine, state and decision, set here by the server, and the
    // judged field's value, the only part of the context the decider is given. A string is given as its text, anything
    // else as its JSON.
    private static Func<JsonObject, string?, DecisionAsking> AskingOf(
        string machine,
        string state,
        DeclaredDecision decision
    ) => (context, _) => DecisionAsking.Of(machine, state, decision, context);

    private void ConfigureTimers<TState, TTrigger>(IMachineBuilder<TState, TTrigger> m)
        where TState : struct, Enum
        where TTrigger : struct, Enum
    {
        foreach (var node in ir["timers"] as JsonArray ?? [])
        {
            var timer = node.NotNull().AsObject();
            var state = timer["state"].NotNull().GetValue<string>();
            var target = State<TState>(timer["target"]);
            if (timer["after"] is { } after)
            {
                m.In(State<TState>(state)).After(Duration(after)).GoTo(target);
                continue;
            }
            // A duration read from the context: the field's property on the state's emitted context record.
            var field = timer["field"].NotNull().AsObject();
            var context = types.Contexts[state];
            var parameter = Expression.Parameter(context, "c");
            var property = context
                .GetProperty(
                    IrTypes.PropertyName(
                        field["name"].NotNull().GetValue<string>(),
                        $"{state}Context"
                    )
                )
                .NotNull();
            var selector = Expression.Lambda(
                typeof(Func<,>).MakeGenericType(context, typeof(TimeSpan?)),
                Expression.Property(parameter, property),
                parameter
            );
            var afterField = typeof(IStateBuilder<TState, TTrigger>)
                .GetMethods()
                .Single(mi =>
                    string.Equals(mi.Name, "After", StringComparison.Ordinal)
                    && mi.IsGenericMethodDefinition
                )
                .MakeGenericMethod(context);
            var builder =
                (ITimerBuilder<TState, TTrigger>)
                    afterField
                        .Invoke(
                            m.In(State<TState>(state)),
                            [selector, Duration(field["min"]), Duration(field["max"])]
                        )
                        .NotNull();
            builder.GoTo(target);
        }
    }

    // Who may start, read and fire the machine, from its entry in the host file. A user's machine is read and discarded
    // by its owner, narrowed by the read rule's roles (ADR 0058).
    private void ConfigureAccess<TState, TTrigger>(IMachineBuilder<TState, TTrigger> m)
        where TState : struct, Enum
        where TTrigger : struct, Enum
    {
        if (host.IsSystem)
            return;
        if (host.Start is { } start)
            typeof(IrReplay)
                .GetMethod(nameof(StartWith), BindingFlags.NonPublic | BindingFlags.Static)
                .NotNull()
                .MakeGenericMethod(typeof(TState), typeof(TTrigger), types.Start)
                .Invoke(null, [m, start]);
        if (host.Read is { } read)
        {
            m.Get(r => OwnerOnly(r, read));
            m.Watch(r => OwnerOnly(r, read));
            m.Discard(r => OwnerOnly(r, read));
        }
        // Roles that read every owner's instances: one set, each role an alternative, as the derivation writes it.
        if (host.ReadBy is { } readBy)
            m.ReadBy(readBy.RoleSets[0].ToArray());
        foreach (var (trigger, rule) in host.MovedBy)
            m.MovedBy(Enum.Parse<TTrigger>(trigger), rule.RoleSets[0].ToArray());
    }

    private static void StartWith<TState, TTrigger, TStart>(
        IMachineBuilder<TState, TTrigger> m,
        AccessRule rule
    )
        where TState : struct, Enum
        where TTrigger : struct, Enum =>
        m.Start<TStart>(s =>
        {
            if (rule.IsAnyAuthenticated)
                s.AnyAuthenticated();
            else
                foreach (var set in rule.RoleSets)
                    s.Requires([.. set]);
        });

    private static void OwnerOnly(IReadRuleBuilder r, AccessRule read)
    {
        r.OwnerOnly();
        foreach (var set in read.RoleSets)
            r.Requires([.. set]);
    }

    private static void Apply<TState, TTrigger>(
        ITransitionBuilder<TState, TTrigger> t,
        AccessRule rule
    )
        where TState : struct, Enum
        where TTrigger : struct, Enum
    {
        if (rule.IsAnyAuthenticated)
            t.AnyAuthenticated();
        else
            foreach (var set in rule.RoleSets)
                t.Requires([.. set]);
    }

    private static void ConfigureDifferential<TState, TTrigger>(
        IDifferentialBuilder<TState, TTrigger> d,
        JsonObject differential
    )
        where TState : struct, Enum
        where TTrigger : struct, Enum
    {
        foreach (var (name, samples) in differential["samples"] as JsonObject ?? [])
        foreach (var sample in samples.NotNull().AsArray())
            if (OutcomeTriggers.TryParse(name, out var state, out _))
                d.OutcomeSample(Enum.Parse<TState>(state), sample.NotNull().DeepClone());
            else
                d.Sample(Enum.Parse<TTrigger>(name), sample.NotNull().DeepClone());
        foreach (var (state, seeds) in differential["seeds"] as JsonObject ?? [])
        // One seed is written as the context itself, several as a list of them.
        foreach (var seed in seeds is JsonArray several ? several.ToArray() : [seeds])
            d.Seed(Enum.Parse<TState>(state), seed.NotNull().DeepClone().AsObject());
        foreach (var context in differential["contexts"] as JsonArray ?? [])
            d.Probe(context.NotNull().DeepClone().AsObject());
    }

    private static TState State<TState>(JsonNode? name)
        where TState : struct, Enum => Enum.Parse<TState>(name.NotNull().GetValue<string>());

    private static TState State<TState>(string name)
        where TState : struct, Enum => Enum.Parse<TState>(name);

    private static TimeSpan Duration(JsonNode? node) =>
        IsoDuration.TryParse(node.NotNull().GetValue<string>(), out var duration)
            ? duration
            : throw new InvalidOperationException($"'{node}' is not an ISO-8601 duration.");
}
