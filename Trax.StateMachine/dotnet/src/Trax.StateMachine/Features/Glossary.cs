using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Trax.Core.Extensions;

namespace Trax.StateMachine.Features;

/// <summary>
/// What the words of a set of features mean (<c>conformance/glossary.schema.json</c>, version 1; ADR
/// <c>Trax.Docs/adr/0058</c>). <see cref="Read"/> accepts exactly what the schema accepts, then refuses a glossary
/// whose names do not agree: an owner that is not an actor, a phrase two things could mean, a placeholder that is no
/// input, a view of something it does not read. Every refusal is a <see cref="FormatException"/> naming the key.
/// </summary>
internal sealed partial record Glossary(
    IReadOnlyDictionary<string, GlossaryActor> Actors,
    IReadOnlyDictionary<string, GlossaryMachine> Machines,
    IReadOnlyDictionary<string, GlossaryView> Views
)
{
    /// <summary>The only version this reader reads.</summary>
    internal const int Version = 1;

    private const string Document = "glossary";

    /// <summary>The decisions the machines make, by name.</summary>
    internal IReadOnlyDictionary<string, DeclaredDecision> Decisions { get; init; } =
        new Dictionary<string, DeclaredDecision>(StringComparer.Ordinal);

    /// <summary>Reads a glossary from its JSON text.</summary>
    /// <exception cref="FormatException">The text is not a glossary this reader accepts; the message names the key.</exception>
    internal static Glossary Read(string json)
    {
        var at = new At(Document, "");
        var root = At.Parse(json, Document);
        at.Closed(root, "version", "actors", "decisions", "machines", "views");
        if (at["version"].Number(at.Required(root, "version")) != Version)
            throw at["version"].Fail($"must be {Version}.");

        var actors = Map(at["actors"], at.Required(root, "actors"), 1, Names.WordAt, ReadActor);
        var decisions = root.ContainsKey("decisions")
            ? Map(
                at["decisions"],
                root["decisions"],
                0,
                Names.MachineIdAt,
                (a, name, decision) => DeclaredDecision.Read(a, decision, name)
            )
            : new Dictionary<string, DeclaredDecision>(StringComparer.Ordinal);
        var machines = Map(
            at["machines"],
            at.Required(root, "machines"),
            1,
            Names.MachineIdAt,
            (a, id, machine) => ReadMachine(a, id, machine, decisions)
        );
        var views = root.ContainsKey("views")
            ? Map(at["views"], root["views"], 0, Names.PhraseAt, ReadView)
            : new Dictionary<string, GlossaryView>(StringComparer.Ordinal);

        var glossary = new Glossary(actors, machines, views) { Decisions = decisions };
        glossary.Check(at);
        return glossary;
    }

    private static Dictionary<string, T> Map<T>(
        At at,
        JsonNode? node,
        int minProperties,
        Func<At, JsonNode?, string> name,
        Func<At, string, JsonObject, T> read
    )
    {
        var map = at.Object(node);
        if (map.Count < minProperties)
            throw at.Fail(
                string.Create(CultureInfo.InvariantCulture, $"must hold at least {minProperties}.")
            );
        var result = new Dictionary<string, T>(StringComparer.Ordinal);
        foreach (var (key, value) in map)
        {
            name(at[key], JsonValue.Create(key));
            result[key] = read(at[key], key, at[key].Object(value));
        }
        return result;
    }

    private static GlossaryActor ReadActor(At at, string name, JsonObject actor)
    {
        at.Closed(actor, "noun", "roles", "anyAuthenticated");
        var noun = Names.PhraseAt(at["noun"], at.Required(actor, "noun"));
        var hasRoles = actor.ContainsKey("roles");
        var any = actor.ContainsKey("anyAuthenticated");
        // A role-less actor would derive rules that admit any signed-in caller, so saying so is required.
        if (hasRoles == any)
            throw at.Fail("must give 'roles', or 'anyAuthenticated': true, and not both.");
        if (any)
            at["anyAuthenticated"].True(actor["anyAuthenticated"]);
        var roles = hasRoles
            ? at["roles"].Distinct(actor["roles"], 1, (a, n) => a.Text(n, 1, 128))
            : [];
        return new GlossaryActor(name, noun, roles, any);
    }

    private static GlossaryMachine ReadMachine(
        At at,
        string id,
        JsonObject machine,
        IReadOnlyDictionary<string, DeclaredDecision> decisions
    )
    {
        CloseMachine(at, machine);
        var head = ReadMachineHead(at, machine);

        var (states, shapes) = ReadStates(at, machine);
        var version = ReadVersion(at, machine);
        var initialContext = machine.ContainsKey("initialContext")
            ? (JsonObject)at["initialContext"].Object(machine["initialContext"]).DeepClone()
            : null;
        var differential = machine.ContainsKey("differential");
        if (differential)
            at["differential"].True(machine["differential"]);

        var triggers = machine.ContainsKey("triggers")
            ? Map(at["triggers"], machine["triggers"], 0, Names.MemberAt, ReadTrigger)
            : new(StringComparer.Ordinal);
        var guards = machine.ContainsKey("guards")
            ? Map(at["guards"], machine["guards"], 0, Names.WordAt, ReadGuard)
            : new(StringComparer.Ordinal);
        var invokes = ReadInvokes(at, machine, decisions);
        var links = machine.ContainsKey("links")
            ? Map(at["links"], machine["links"], 0, Names.PhraseAt, ReadLink)
            : new(StringComparer.Ordinal);
        var rules = ReadHandlers(at, machine, "rules", rule: true);
        var reductions = ReadHandlers(at, machine, "reductions", rule: false);
        var lookups = machine.ContainsKey("lookups")
            ? Map(at["lookups"], machine["lookups"], 0, Names.WordAt, ReadLookup)
            : new(StringComparer.Ordinal);
        var migrations = ReadMigrations(at, machine);
        IReadOnlyList<string> readBy = machine.ContainsKey("readBy")
            ? at["readBy"].Distinct(machine["readBy"], 1, Names.WordAt)
            : [];

        return new GlossaryMachine(
            id,
            head.OwnedBy,
            head.Key,
            head.Reference,
            head.Start,
            head.Initial,
            head.Context,
            head.ContextNames,
            states,
            triggers,
            guards,
            invokes,
            links
        )
        {
            KeyedBy = head.KeyedBy,
            Version = version,
            InitialContext = initialContext,
            Differential = differential,
            Shapes = shapes,
            Rules = rules,
            Reductions = reductions,
            Lookups = lookups,
            Migrations = migrations,
            ReadBy = readBy,
        };
    }

    /// <summary>The most context fields one lookup is given.</summary>
    internal const int MaxLookupFields = 16;

    // A lookup's IMachineLookup class or the fields its delegate is given, and the value an in-memory run gives in its
    // place.
    private static GlossaryLookup ReadLookup(At at, string name, JsonObject lookup)
    {
        at.Closed(lookup, "type", "from", "example");
        var example = at.Required(lookup, "example")?.DeepClone();
        if (lookup.ContainsKey("from") == lookup.ContainsKey("type"))
            throw at.Fail(
                "has a 'type' (an IMachineLookup class) or a 'from' (the fields its delegate is given), one."
            );
        if (lookup.ContainsKey("type"))
            return new GlossaryLookup(name, Names.TrainAt(at["type"], lookup["type"]), example);
        var fields = at["from"].Distinct(lookup["from"], minItems: 1, Names.WordAt);
        if (fields.Count > MaxLookupFields)
            throw at["from"]
                .Fail(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"names {fields.Count} fields, and a lookup is given at most {MaxLookupFields}."
                    )
                );
        return new GlossaryLookup(name, Type: null, example) { From = fields };
    }

    // What a machine is and who owns it: everything it gives before its states.
    private sealed record MachineHead(
        IReadOnlyList<string>? OwnedBy,
        string? Key,
        IReadOnlyList<string>? KeyedBy,
        string Reference,
        string? Start,
        string Initial,
        JsonArray Context,
        IReadOnlyList<string> ContextNames
    );

    private static void CloseMachine(At at, JsonObject machine) =>
        at.Closed(
            machine,
            "ownedBy",
            "readBy",
            "system",
            "noun",
            "name",
            "start",
            "initial",
            "context",
            "states",
            "triggers",
            "guards",
            "invokes",
            "links",
            "version",
            "initialContext",
            "differential",
            "rules",
            "reductions",
            "lookups",
            "migrations"
        );

    private static MachineHead ReadMachineHead(At at, JsonObject machine)
    {
        var owned = machine.ContainsKey("ownedBy");
        var system = machine.ContainsKey("system");
        if (owned == system)
            throw at.Fail("must give 'ownedBy' an actor, or 'system' a key, and not both.");
        // A user's machine is referred to by its noun and its owner ("Ada's order"), a system machine by its name.
        if (owned && machine.ContainsKey("name"))
            throw at["name"].Fail("is a system machine's; a user's machine has a 'noun'.");
        if (system && machine.ContainsKey("noun"))
            throw at["noun"].Fail("is a user's machine's; a system machine has a 'name'.");
        // One owning actor, or several, each a person of which owns instances of their own.
        IReadOnlyList<string>? ownedBy =
            !owned ? null
            : machine["ownedBy"] is JsonArray
                ? at["ownedBy"].Distinct(machine["ownedBy"], 1, Names.WordAt)
            : [Names.WordAt(at["ownedBy"], machine["ownedBy"])];
        // A system machine is one instance at a fixed key, or one per key host code starts ({ "keyedBy": [...] }).
        string? key = null;
        IReadOnlyList<string>? keyedBy = null;
        if (system && machine["system"] is JsonObject keyed)
            keyedBy = KeyedBy(at["system"], keyed);
        else if (system)
            key = Names.SystemKeyAt(at["system"], machine["system"]);
        var reference = Names.PhraseAt(
            at[owned ? "noun" : "name"],
            at.Required(machine, owned ? "noun" : "name")
        );
        var start = machine.ContainsKey("start")
            ? Names.PhraseAt(at["start"], machine["start"])
            : null;
        var initial = Names.MemberAt(at["initial"], at.Required(machine, "initial"));
        var (context, contextNames) = machine.ContainsKey("context")
            ? IrShapes.Fields(at["context"], machine["context"])
            : ([], []);
        return new MachineHead(
            ownedBy,
            key,
            keyedBy,
            reference,
            start,
            initial,
            context,
            contextNames
        );
    }

    private static (
        Dictionary<string, string> States,
        Dictionary<string, GlossaryState> Shapes
    ) ReadStates(At at, JsonObject machine)
    {
        var statesAt = at["states"];
        var given = statesAt.Object(at.Required(machine, "states"));
        if (given.Count == 0)
            throw statesAt.Fail("must hold at least 1.");
        var states = new Dictionary<string, string>(StringComparer.Ordinal);
        var shapes = new Dictionary<string, GlossaryState>(StringComparer.Ordinal);
        foreach (var (name, node) in given)
        {
            Names.MemberAt(statesAt[name], JsonValue.Create(name));
            var shape = ReadState(statesAt[name], name, node);
            states[name] = shape.Phrase;
            shapes[name] = shape;
        }
        return (states, shapes);
    }

    private static int ReadVersion(At at, JsonObject machine)
    {
        var version = 1;
        if (machine.ContainsKey("version"))
        {
            var number = at["version"].Integer(machine["version"]);
            if (number < 1 || number > int.MaxValue)
                throw at["version"].Fail($"must be from 1 to {int.MaxValue}.");
            version = (int)number;
        }
        return version;
    }

    private static Dictionary<string, GlossaryHandler> ReadHandlers(
        At at,
        JsonObject machine,
        string key,
        bool rule
    ) =>
        machine.ContainsKey(key)
            ? Map(at[key], machine[key], 0, CustomNameAt, (a, n, o) => ReadHandler(a, n, o, rule))
            : new(StringComparer.Ordinal);

    private static SortedDictionary<int, string> ReadMigrations(At at, JsonObject machine)
    {
        var migrations = new SortedDictionary<int, string>();
        if (machine.ContainsKey("migrations"))
            foreach (var (from, type) in at["migrations"].Object(machine["migrations"]))
            {
                var m = at["migrations"][from];
                migrations[HostFile.MigrationVersionAt(m, from)] = Names.TrainAt(m, type);
            }
        return migrations;
    }

    // A state is its phrase, or { phrase, committed, requires, context }: committed, the rule its context must meet, and
    // a context of its own in place of the machine's.
    private static GlossaryState ReadState(At at, string name, JsonNode? node)
    {
        if (node is not JsonObject shape)
            return new GlossaryState(
                name,
                Names.PhraseAt(at, node),
                Committed: false,
                Requires: null,
                Context: null,
                ContextNames: null
            );
        at.Closed(shape, "phrase", "committed", "requires", "context", "ends");
        var phrase = Names.PhraseAt(at["phrase"], at.Required(shape, "phrase"));
        if (shape.ContainsKey("committed"))
            at["committed"].True(shape["committed"]);
        var requires = shape.ContainsKey("requires")
            ? IrShapes.Rule(at["requires"], shape["requires"])
            : null;
        var (context, contextNames) = shape.ContainsKey("context")
            ? IrShapes.Fields(at["context"], shape["context"])
            : ((JsonArray?)null, (List<string>?)null);
        return new GlossaryState(
            name,
            phrase,
            shape.ContainsKey("committed"),
            requires,
            context,
            contextNames
        )
        {
            Ends = shape.ContainsKey("ends")
                ? at["ends"].OneOf(shape["ends"], "done", "failed")
                : null,
        };
    }

    /// <summary>The most parts a keyed system machine's key has.</summary>
    internal const int MaxKeyParts = 8;

    /// <summary>A keyed system machine's <c>{ "keyedBy": [...] }</c>: the names of its key's parts, in order.</summary>
    internal static IReadOnlyList<string> KeyedBy(At at, JsonObject keyed)
    {
        at.Closed(keyed, "keyedBy");
        var parts = at["keyedBy"].Distinct(at.Required(keyed, "keyedBy"), 1, Names.WordAt);
        if (parts.Count > MaxKeyParts)
            throw at["keyedBy"].Fail($"must hold at most {MaxKeyParts}.");
        return parts;
    }

    // A custom rule's or reduction's name, as the IR carries it (checkout:add-item).
    private static string CustomNameAt(At at, JsonNode? node) => at.Text(node, 1, 200);

    // A custom rule's or reduction's C# type, and the example an in-memory run answers with in its place: whether the
    // rule holds, or the fields the reduction sets.
    private static GlossaryHandler ReadHandler(At at, string name, JsonObject handler, bool rule)
    {
        at.Closed(handler, "type", "example");
        var type = Names.TrainAt(at["type"], at.Required(handler, "type"));
        var example = at.Required(handler, "example");
        JsonNode copy = rule
            ? JsonValue.Create(at["example"].Boolean(example))
            : at["example"].Object(example).DeepClone();
        return new GlossaryHandler(name, type, copy);
    }

    // A run-once effect: its ISnapshotEffect interface, the key its claims are taken under, and the receipt an in-memory
    // run answers with in its place.
    private static GlossaryEffect ReadEffect(At at, JsonObject effect)
    {
        at.Closed(effect, "type", "keyPrefix", "example");
        return new GlossaryEffect(
            Names.TrainAt(at["type"], at.Required(effect, "type")),
            effect.ContainsKey("keyPrefix")
                ? at["keyPrefix"].Text(effect["keyPrefix"], 1, 200)
                : null,
            at["example"].Text(at.Required(effect, "example"), 1, 200)
        );
    }

    private static GlossaryTrigger ReadTrigger(At at, string name, JsonObject trigger)
    {
        at.Closed(trigger, "phrase", "input", "reduce", "effect", "guard", "checks", "movedBy");
        var phrase = Names.PhraseAt(at["phrase"], at.Required(trigger, "phrase"));
        var (input, inputNames) = trigger.ContainsKey("input")
            ? IrShapes.Fields(at["input"], trigger["input"])
            : ([], []);
        var reduce = trigger.ContainsKey("reduce")
            ? IrShapes.Reduction(at["reduce"], trigger["reduce"])
            : null;
        var effect = trigger.ContainsKey("effect")
            ? ReadEffect(at["effect"], at["effect"].Object(trigger["effect"]))
            : null;
        var guard = trigger.ContainsKey("guard")
            ? Names.WordAt(at["guard"], trigger["guard"])
            : null;
        var checks = trigger.ContainsKey("checks")
            ? at["checks"].Distinct(at.Required(trigger, "checks"), 1, Names.WordAt)
            : [];
        var movedBy = trigger.ContainsKey("movedBy")
            ? at["movedBy"].Distinct(at.Required(trigger, "movedBy"), 1, Names.WordAt)
            : [];
        return new GlossaryTrigger(name, phrase, input, inputNames, reduce)
        {
            Effect = effect,
            Guard = guard,
            Checks = checks,
            MovedBy = movedBy,
        };
    }

    private static GlossaryGuard ReadGuard(At at, string name, JsonObject guard)
    {
        at.Closed(guard, "holds", "fails", "rule");
        var rule = IrShapes.Rule(at["rule"], at.Required(guard, "rule"));
        // A guard on the trigger's input is shown by the When's value, never by a Given or a Then, so it needs no
        // phrases; one that reads the context is set up and checked by them.
        var onInput = GlossaryGuard.ReadsOnlyInput(IrMachine.ReadRule(rule));
        string? Phrase(string key)
        {
            if (guard.ContainsKey(key))
                return Names.PhraseAt(at[key], guard[key]);
            if (onInput)
                return null;
            throw at.Fail(
                $"has no '{key}' phrase. A guard that reads the context is set up by a Given and checked by a Then, so it needs both 'holds' and 'fails'; only one that reads nothing but the trigger's input may leave them out."
            );
        }
        return new GlossaryGuard(name, Phrase("holds"), Phrase("fails"), rule);
    }

    // Each state's invoke: a train it runs, or a decision it makes.
    private static Dictionary<string, GlossaryInvoke> ReadInvokes(
        At at,
        JsonObject machine,
        IReadOnlyDictionary<string, DeclaredDecision> decisions
    ) =>
        machine.ContainsKey("invokes")
            ? Map(
                at["invokes"],
                machine["invokes"],
                0,
                Names.MemberAt,
                (a, state, invoke) =>
                    invoke.ContainsKey("decides") ? ReadDecides(a, state, invoke, decisions)
                    : invoke.ContainsKey("spawns") ? ReadSpawn(a, state, invoke)
                    : ReadInvoke(a, state, invoke)
            )
            : new(StringComparer.Ordinal);

    // A state that spawns a machine, and where the parent goes when the child ends, fails or disappears.
    private static GlossaryInvoke ReadSpawn(At at, string state, JsonObject invoke)
    {
        at.Closed(invoke, "spawns", "outcomes");
        var child = Names.MachineIdAt(at["spawns"], invoke["spawns"]);
        var outcomes = Map(
            at["outcomes"],
            at.Required(invoke, "outcomes"),
            1,
            Names.PhraseAt,
            ReadOutcome
        );
        return new GlossaryInvoke(
            state,
            Train: "",
            new Dictionary<string, string>(StringComparer.Ordinal),
            [],
            [],
            outcomes,
            new Dictionary<string, JsonObject>(StringComparer.Ordinal)
        )
        {
            Spawns = child,
        };
    }

    private static GlossaryInvoke ReadInvoke(At at, string state, JsonObject invoke)
    {
        at.Closed(invoke, "train", "input", "output", "outcomes", "examples");
        var train = Names.TrainAt(at["train"], at.Required(invoke, "train"));
        var input = new Dictionary<string, string>(StringComparer.Ordinal);
        if (invoke.ContainsKey("input"))
            foreach (var (field, from) in at["input"].Object(invoke["input"]))
            {
                Names.FieldNameAt(at["input"][field], JsonValue.Create(field));
                input[field] = Names.FieldNameAt(at["input"][field], from);
            }
        var (output, outputNames) = invoke.ContainsKey("output")
            ? IrShapes.Fields(at["output"], invoke["output"])
            : ([], []);
        var outcomes = Map(
            at["outcomes"],
            at.Required(invoke, "outcomes"),
            1,
            Names.PhraseAt,
            ReadOutcome
        );
        var examples = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        if (invoke.ContainsKey("examples"))
            foreach (var (phrase, example) in at["examples"].Object(invoke["examples"]))
            {
                Names.PhraseAt(at["examples"][phrase], JsonValue.Create(phrase));
                examples[phrase] = (JsonObject)at["examples"][phrase].Object(example).DeepClone();
            }
        return new GlossaryInvoke(state, train, input, output, outputNames, outcomes, examples);
    }

    private static GlossaryOutcome ReadOutcome(At at, string phrase, JsonObject outcome)
    {
        at.Closed(outcome, "outcome", "when", "reduce");
        return new GlossaryOutcome(
            phrase,
            at["outcome"].OneOf(at.Required(outcome, "outcome"), "done", "failed", "cancelled"),
            outcome.ContainsKey("when") ? IrShapes.Rule(at["when"], outcome["when"]) : null,
            outcome.ContainsKey("reduce")
                ? IrShapes.Reduction(at["reduce"], outcome["reduce"])
                : null
        );
    }

    private static GlossaryLink ReadLink(At at, string phrase, JsonObject link)
    {
        at.Closed(link, "machine", "field");
        return new GlossaryLink(
            phrase,
            Names.MachineIdAt(at["machine"], at.Required(link, "machine")),
            Names.FieldNameAt(at["field"], at.Required(link, "field"))
        );
    }

    private static GlossaryView ReadView(At at, string name, JsonObject view)
    {
        at.Closed(view, "reads", "fields");
        var (reads, fields) = Features.Views.Read(at, view);
        return new GlossaryView(name, reads, fields);
    }

    // The checks that need more than one key at a time.
    private void Check(At at)
    {
        // Every phrase that makes a step is unique across the glossary, compared as the step it makes: a user machine's
        // {subject} is its noun, so two machines may share "cancels {subject}" and "Ada cancels her order" still means
        // one thing. The words for a machine's states and guards follow a reference to it, so they are unique within
        // the machine. Actor nouns are one namespace, and machine nouns and system names another.
        var steps = new Dictionary<string, string>(StringComparer.Ordinal);
        var nouns = new Dictionary<string, string>(StringComparer.Ordinal);
        var references = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var actor in Actors.Values)
            Unique(nouns, at["actors"][actor.Name]["noun"], actor.Noun);

        var systemKeys = Machines.ToDictionary(
            m => m.Key,
            m => m.Value.SystemKey,
            StringComparer.Ordinal
        );
        foreach (var machine in Machines.Values)
            CheckMachine(at["machines"][machine.Id], machine, steps, references);

        foreach (var actor in Actors.Values)
            FirstPerson(at["actors"][actor.Name]["noun"], actor.Noun);

        Features.Views.CheckNames(at["views"], Views.Values.Select(v => (v.Name, v.Reads)));
        CheckViews(at, systemKeys);
        CheckDecisionsUsed(at);
    }

    private static void Unique(Dictionary<string, string> seen, At where, string phrase)
    {
        if (!seen.TryAdd(Names.Normal(phrase), where.Pointer))
            throw where.Fail(
                $"'{phrase}' is also at {seen[Names.Normal(phrase)]}: a step must mean one thing."
            );
    }

    private void CheckMachine(
        At m,
        GlossaryMachine machine,
        Dictionary<string, string> steps,
        Dictionary<string, string> references
    )
    {
        CheckOwnerAndContext(m, machine);

        Unique(references, ReferenceAt(m, machine), machine.Reference);
        if (machine.Start is { } start)
            Unique(steps, m["start"], start);

        var own = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (state, phrase) in machine.States)
            Unique(own, m["states"][state], phrase);
        foreach (var guard in machine.Guards.Values)
        {
            if (guard.Holds is { } holds)
                Unique(own, m["guards"][guard.Name]["holds"], holds);
            if (guard.Fails is { } fails)
                Unique(own, m["guards"][guard.Name]["fails"], fails);
        }

        foreach (var trigger in machine.Triggers.Values)
            CheckTrigger(m, machine, trigger, steps);

        foreach (var invoke in machine.Invokes.Values)
        {
            if (invoke.Decision is { } decision)
                CheckDecides(m["invokes"][invoke.State], machine, invoke, decision);
            CheckInvoke(m, machine, invoke, steps);
            if (invoke.Spawns is not null)
                CheckSpawn(m["invokes"][invoke.State], machine, invoke);
        }
        CheckEnds(m, machine);

        foreach (var link in machine.Links.Values)
            CheckLink(m, machine, link, steps);

        CheckHandlers(m, machine);

        // Only a trigger's or a link's phrase holds a placeholder, so a brace anywhere else is a mistake.
        foreach (var (where, phrase) in OtherPhrases(m, machine))
            if (phrase.AsSpan().IndexOfAny('{', '}') >= 0)
                throw where.Fail("only a trigger's or a link's phrase may hold a {placeholder}.");

        // Features name their people, so no phrase speaks as one of them.
        foreach (var (where, phrase) in AllPhrases(m, machine))
            FirstPerson(where, phrase);
    }

    // Who fires a trigger on every owner's instances: readers of the machine, each checked as one when it is read.
    private static void CheckMovedBy(At m, GlossaryMachine machine)
    {
        foreach (var (name, trigger) in machine.Triggers)
        {
            if (trigger.MovedBy.Count > 0 && trigger.Effect is not null)
                throw m["triggers"]
                    [name]["movedBy"]
                    .Fail("is on a trigger that runs an effect, which its owner sends.");
            for (var i = 0; i < trigger.MovedBy.Count; i++)
                if (!machine.ReadBy.Contains(trigger.MovedBy[i], StringComparer.Ordinal))
                    throw m["triggers"]
                        [name]["movedBy"][i]
                        .Fail(
                            $"'{trigger.MovedBy[i]}' is not under the machine's 'readBy': an actor that moves an instance it does not own reads it too."
                        );
        }
    }

    // Who reads every owner's instances: actors named by roles, never the owners themselves, and only on a user's machine.
    private void CheckReadBy(At m, GlossaryMachine machine)
    {
        if (machine.ReadBy.Count == 0)
            return;
        var at = m["readBy"];
        if (machine.IsSystem)
            throw at.Fail("is a user's machine's: a system machine is read through a view.");
        for (var i = 0; i < machine.ReadBy.Count; i++)
        {
            var reader = machine.ReadBy[i];
            if (!Actors.TryGetValue(reader, out var actor))
                throw at[i].Fail($"'{reader}' is not an actor.");
            if (actor.AnyAuthenticated)
                throw at[i]
                    .Fail(
                        $"'{reader}' is anyone signed in, so every caller would read every owner's instances: name an actor with roles."
                    );
            if (machine.OwnedBy?.Contains(reader, StringComparer.Ordinal) == true)
                throw at[i]
                    .Fail(
                        $"'{reader}' owns the machine, so every owner would read every other's: an owner reads their own already."
                    );
        }
        // The read is granted by role, so an owning actor holding one of the readers' roles would read every owner's.
        var roles = machine
            .ReadBy.SelectMany(r => Actors[r].Roles)
            .ToHashSet(StringComparer.Ordinal);
        foreach (var owner in machine.OwnedBy ?? [])
            if (Actors.TryGetValue(owner, out var actor) && actor.Roles.Any(roles.Contains))
                throw at.Fail(
                    $"names a role '{owner}' holds too, so every {owner} would read every other's instances: give the readers a role of their own."
                );
    }

    private void CheckOwnerAndContext(At m, GlossaryMachine machine)
    {
        foreach (var owner in machine.OwnedBy ?? [])
            if (!Actors.ContainsKey(owner))
                throw m["ownedBy"].Fail($"'{owner}' is not an actor.");
        CheckReadBy(m, machine);
        CheckMovedBy(m, machine);
        if (
            machine.SystemKey is { } key
            && !key.StartsWith(machine.Id + "/", StringComparison.Ordinal)
        )
            throw m["system"].Fail($"must start with the machine's id, '{machine.Id}/'.");
        if (machine.IsSystem && machine.Start is not null)
            throw m["start"]
                .Fail(
                    "a system machine is started by the host (or, keyed, by host code), never by a step."
                );
        if (!machine.States.ContainsKey(machine.Initial))
            throw m["initial"].Fail($"'{machine.Initial}' is not one of its states.");

        Distinct(m["context"], machine.ContextNames);
        if (machine.AllContextNames.Contains(HostInvoke.Owner))
            throw m["context"]
                .Fail(
                    $"has a field named '{HostInvoke.Owner}', which a train's input reads as the owner."
                );
        if (machine.ContextNames.Contains(ViewField.State, StringComparer.Ordinal))
            throw m["context"]
                .Fail("has a field named 'state', which a view reads as the machine's state.");
        foreach (var shape in machine.Shapes.Values.Where(s => s.ContextNames is not null))
        {
            var c = m["states"][shape.Name]["context"];
            Distinct(c, shape.ContextNames.NotNull());
            if (shape.ContextNames.NotNull().Contains(ViewField.State, StringComparer.Ordinal))
                throw c.Fail(
                    "has a field named 'state', which a view reads as the machine's state."
                );
        }
    }

    private static void CheckTrigger(
        At m,
        GlossaryMachine machine,
        GlossaryTrigger trigger,
        Dictionary<string, string> steps
    )
    {
        var t = m["triggers"][trigger.Name];
        if (trigger.Guard is { } named && !machine.Guards.ContainsKey(named))
            throw t["guard"].Fail($"'{named}' is not one of the machine's guards.");
        if (trigger.Checks.Count > 0 && trigger.Guard is null)
            throw t["checks"]
                .Fail("needs a guard before it: a move's checks follow the guard that decides it.");
        foreach (var check in trigger.Checks)
        {
            if (!machine.Guards.ContainsKey(check))
                throw t["checks"].Fail($"'{check}' is not one of the machine's guards.");
            if (string.Equals(check, trigger.Guard, StringComparison.Ordinal))
                throw t["checks"].Fail($"names '{check}', which already guards the trigger.");
        }
        Unique(steps, t["phrase"], Said(trigger.Phrase, machine));
        Distinct(t["input"], trigger.InputNames);
        if (trigger.InputNames.Contains(SubjectSlot, StringComparer.Ordinal))
            throw t["input"]
                .Fail($"has a field named '{SubjectSlot}', which a phrase uses for the machine.");
        var placeholders = Placeholders(t["phrase"], trigger.Phrase).ToList();
        var subjects = placeholders.Count(p =>
            string.Equals(p, SubjectSlot, StringComparison.Ordinal)
        );
        // A user's instance is named by its owner where {subject} is, a keyed system machine's by its name and
        // key there; a system machine at a fixed key is named by its name.
        if (!machine.IsSystem && subjects != 1)
            throw t["phrase"]
                .Fail(
                    $"must say where the {machine.Reference} goes, once, as {{{SubjectSlot}}}: "
                        + $"'places {{{SubjectSlot}}}' is said 'Ada places her {machine.Reference}'."
                );
        if (machine.KeyedBy is not null && subjects != 1)
            throw t["phrase"]
                .Fail(
                    $"must say where the {machine.Reference} and its key go, once, as {{{SubjectSlot}}}: "
                        + $"'{{{SubjectSlot}}} is closed' is said '{machine.Reference} \"T-1\" is closed'."
                );
        if (machine.SystemKey is not null && subjects != 0)
            throw t["phrase"]
                .Fail(
                    $"names a system machine, which is '{machine.Reference}', never {{{SubjectSlot}}}."
                );
        foreach (
            var placeholder in placeholders.Where(p =>
                !string.Equals(p, SubjectSlot, StringComparison.Ordinal)
            )
        )
            if (!trigger.InputNames.Contains(placeholder, StringComparer.Ordinal))
                throw t["phrase"]
                    .Fail($"'{{{placeholder}}}' is not one of the trigger's input fields.");
    }

    private static void CheckInvoke(
        At m,
        GlossaryMachine machine,
        GlossaryInvoke invoke,
        Dictionary<string, string> steps
    )
    {
        var v = m["invokes"][invoke.State];
        if (!machine.States.ContainsKey(invoke.State))
            throw v.Fail($"'{invoke.State}' is not one of the machine's states.");
        foreach (var (field, from) in invoke.Input)
            if (string.Equals(from, HostInvoke.Owner, StringComparison.Ordinal))
            {
                // The owner's id is the server's to give, and a system machine has none.
                if (machine.IsSystem)
                    throw v["input"]
                        [field]
                        .Fail($"a system machine has no owner, so nothing is {HostInvoke.Owner}.");
            }
            else if (!machine.AllContextNames.Contains(from))
                throw v["input"]
                    [field]
                    .Fail($"'{from}' is not one of the machine's context fields.");
        Distinct(v["output"], invoke.OutputNames);
        foreach (var outcome in invoke.Outcomes.Values)
            Unique(steps, v["outcomes"][outcome.Phrase], outcome.Phrase);
        foreach (var phrase in invoke.Examples.Keys)
        {
            if (!invoke.Outcomes.TryGetValue(phrase, out var outcome))
                throw v["examples"][phrase].Fail("is not one of the outcomes.");
            if (!string.Equals(outcome.Kind, "done", StringComparison.Ordinal))
                throw v["examples"]
                    [phrase]
                    .Fail($"is a {outcome.Kind} outcome, which has no output to give.");
        }
    }

    // A spawn names another machine of the glossary, owned the way its parent is, so its child is the parent's owner's
    // (or the system's); the child declares where it ends; and its readers are among the parent's, so spawning a child
    // never lets anyone read what they could not read in the parent. Its id goes into a uuid context field of the
    // spawning state.
    private void CheckSpawn(At v, GlossaryMachine machine, GlossaryInvoke invoke)
    {
        var id = invoke.Spawns.NotNull();
        if (
            !Machines.TryGetValue(id, out var child)
            || string.Equals(id, machine.Id, StringComparison.Ordinal)
        )
            throw v["spawns"].Fail($"'{id}' is not another machine of the glossary.");
        if (
            child.IsSystem != machine.IsSystem
            || !(child.OwnedBy ?? [])
                .Order(StringComparer.Ordinal)
                .SequenceEqual(
                    (machine.OwnedBy ?? []).Order(StringComparer.Ordinal),
                    StringComparer.Ordinal
                )
        )
            throw v["spawns"]
                .Fail(
                    $"'{id}' is not owned the way '{machine.Id}' is, and a child is its parent's owner's."
                );
        if (!child.Shapes.Values.Any(s => s.Ends is not null))
            throw v["spawns"]
                .Fail(
                    $"'{id}' ends in none of its states, so the parent would wait for good: mark one 'ends'."
                );
        foreach (
            var reader in child.ReadBy.Where(r =>
                !machine.ReadBy.Contains(r, StringComparer.Ordinal)
            )
        )
            throw v["spawns"]
                .Fail(
                    $"'{id}' is read by '{reader}', who does not read '{machine.Id}': a spawn may not widen who reads it."
                );
        var childId = invoke.ChildId.NotNull();
        var field = machine
            .ContextOf(invoke.State)
            .OfType<JsonObject>()
            .FirstOrDefault(f =>
                string.Equals(f["name"]?.GetValue<string>(), childId, StringComparison.Ordinal)
            );
        if (
            field is null
            || !string.Equals(field["format"]?.GetValue<string>(), "uuid", StringComparison.Ordinal)
            || field["nullable"]?.GetValue<bool>() != true
        )
            throw v["spawns"]
                .Fail(
                    $"writes the child's id into '{childId}', which must be a context field of {invoke.State}, a uuid that may be empty."
                );
    }

    // A state the machine ends in waits on nothing: it neither runs a train nor spawns a machine.
    private static void CheckEnds(At m, GlossaryMachine machine)
    {
        foreach (var shape in machine.Shapes.Values.Where(s => s.Ends is not null))
            if (machine.Invokes.ContainsKey(shape.Name))
                throw m["states"]
                    [shape.Name]["ends"]
                    .Fail(
                        $"is on {shape.Name}, which {machine.Invokes[shape.Name].Doing}; a state the machine ends in waits on nothing."
                    );
    }

    private void CheckLink(
        At m,
        GlossaryMachine machine,
        GlossaryLink link,
        Dictionary<string, string> steps
    )
    {
        var l = m["links"][link.Phrase];
        if (Placeholders(l, link.Phrase).ToList() is not [SubjectSlot])
            throw l.Fail(
                $"must say where the linked instance goes, once, as {{{SubjectSlot}}}: "
                    + $"'the receipt for {{{SubjectSlot}}}'."
            );
        if (!Machines.TryGetValue(link.Machine, out var linked))
            throw l["machine"].Fail($"'{link.Machine}' is not a machine.");
        Unique(steps, l, Said(link.Phrase, linked));
        if (linked.IsSystem)
            throw l["machine"]
                .Fail(
                    $"'{link.Machine}' is a system machine, reached at its key, never by a link."
                );
        if (!machine.AllContextNames.Contains(link.Field))
            throw l["field"].Fail($"'{link.Field}' is not one of the machine's context fields.");
    }

    private void CheckViews(At at, Dictionary<string, string?> systemKeys)
    {
        foreach (var view in Views.Values)
        {
            var v = at["views"][view.Name];
            Features.Views.Check(v, view.Reads, view.Fields, systemKeys, Keyed());
            foreach (var field in view.Fields)
            {
                var machine = Machines[field.Machine];
                var f = v["fields"][field.Name];
                if (!field.IsState && !machine.AllContextNames.Contains(field.Source))
                    throw f["from"]
                        .Fail($"'{field.Source}' is not a context field of '{machine.Id}'.");
                if (field.Labels is not null)
                    foreach (var state in field.Labels.Keys)
                        if (!machine.States.ContainsKey(state))
                            throw f["labels"]
                                [state]
                                .Fail($"'{state}' is not a state of '{machine.Id}'.");
            }
        }
    }

    private HashSet<string> Keyed() =>
        Machines
            .Values.Where(m => m.KeyedBy is not null)
            .Select(m => m.Id)
            .ToHashSet(StringComparer.Ordinal);

    // Every custom rule and reduction the machine names has a handler, and every handler is named; one trigger at most
    // runs an effect, sent by a person with no input of theirs; and each version before the machine's has its migration.
    private static void CheckHandlers(At m, GlossaryMachine machine)
    {
        var rules = new SortedSet<string>(StringComparer.Ordinal);
        var reductions = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var trigger in machine.Triggers.Values)
            CustomNames(trigger.Reduce, rules, reductions);
        foreach (var guard in machine.Guards.Values)
            CustomNames(guard.Rule, rules, reductions);
        foreach (var shape in machine.Shapes.Values)
            CustomNames(shape.Requires, rules, reductions);
        foreach (var invoke in machine.Invokes.Values)
        foreach (var outcome in invoke.Outcomes.Values)
        {
            CustomNames(outcome.When, rules, reductions);
            CustomNames(outcome.Reduce, rules, reductions);
        }
        foreach (var name in rules.Where(n => !machine.Rules.ContainsKey(n)))
            throw m["rules"].Fail($"has no '{name}', a custom rule the machine names.");
        foreach (var name in reductions.Where(n => !machine.Reductions.ContainsKey(n)))
            throw m["reductions"].Fail($"has no '{name}', a custom reduction the machine names.");
        foreach (var name in machine.Rules.Keys.Where(n => !rules.Contains(n)))
            throw m["rules"][name].Fail("is a custom rule nothing in the machine names.");
        foreach (var name in machine.Reductions.Keys.Where(n => !reductions.Contains(n)))
            throw m["reductions"][name].Fail("is a custom reduction nothing in the machine names.");
        CheckLookups(m, machine);

        CheckEffects(m, machine);
        CheckMigrations(m, machine);
    }

    // Every lookup a guard reads is bound, and every one bound is read. A state's requirement holds at any time and an
    // outcome is applied with no lookup, so neither reads one; nor does a requirement compare an age.
    private static void CheckLookups(At m, GlossaryMachine machine)
    {
        var read = machine
            .Guards.Values.SelectMany(g => Rules.LookupNames(IrMachine.ReadRule(g.Rule)))
            .ToHashSet(StringComparer.Ordinal);
        foreach (
            var name in read.Where(n => !machine.Lookups.ContainsKey(n))
                .Order(StringComparer.Ordinal)
        )
            throw m["lookups"].Fail($"has no '{name}', a lookup a guard reads.");
        foreach (var name in machine.Lookups.Keys.Where(n => !read.Contains(n)))
            throw m["lookups"][name].Fail("is a lookup no guard reads.");
        var context = machine.AllContextNames;
        foreach (var (name, lookup) in machine.Lookups)
            for (var i = 0; i < (lookup.From?.Count ?? 0); i++)
                if (!context.Contains(lookup.From.NotNull()[i]))
                    throw m["lookups"]
                        [name]["from"][i]
                        .Fail(
                            $"is '{lookup.From.NotNull()[i]}', which is not a context field of the machine."
                        );
        foreach (var (state, shape) in machine.Shapes)
            if (shape.Requires is { } requires && Rules.ReadsFacts(IrMachine.ReadRule(requires)))
                throw m["states"]
                    [state]["requires"]
                    .Fail(
                        "compares an age or reads a lookup, and a state's requirement holds at any time."
                    );
        foreach (var (state, invoke) in machine.Invokes)
        foreach (var (name, outcome) in invoke.Outcomes)
            if (outcome.When is { } when && Rules.LookupNames(IrMachine.ReadRule(when)).Any())
                throw m["invokes"]
                    [state]["outcomes"][name]["when"]
                    .Fail(
                        "reads a lookup, and an outcome is applied with none: compare the train's output."
                    );
    }

    private static void CheckEffects(At m, GlossaryMachine machine)
    {
        var effects = machine.Triggers.Values.Where(t => t.Effect is not null).ToList();
        if (effects.Count > 1)
            throw m["triggers"]
                [effects[1].Name]["effect"]
                .Fail(
                    $"is a second effect; {effects[0].Name} runs one, and a machine runs exactly one."
                );
        foreach (var trigger in effects)
        {
            var e = m["triggers"][trigger.Name]["effect"];
            if (machine.IsSystem)
                throw e.Fail("is on a system machine, and a person sends an effect's trigger.");
            if (
                Placeholders(m["triggers"][trigger.Name]["phrase"], trigger.Phrase)
                    .Any(p => !string.Equals(p, SubjectSlot, StringComparison.Ordinal))
            )
                throw m["triggers"]
                    [trigger.Name]["phrase"]
                    .Fail(
                        "sends an effect, and a client sends an effect's trigger with no input of its own."
                    );
            // The effect runner fires the trigger with the receipt alone.
            if (
                trigger.InputNames.Count > 0
                && (
                    trigger.InputNames is not [ReceiptField]
                    || !string.Equals(
                        trigger.Input[0].NotNull()["type"].NotNull().GetValue<string>(),
                        "string",
                        StringComparison.Ordinal
                    )
                )
            )
                throw m["triggers"]
                    [trigger.Name]["input"]
                    .Fail(
                        $"is fired by the effect runner with the receipt alone: one string field, '{ReceiptField}'."
                    );
        }
    }

    private static void CheckMigrations(At m, GlossaryMachine machine)
    {
        for (var from = 1; from < machine.Version; from++)
            if (!machine.Migrations.ContainsKey(from))
                throw m["migrations"]
                    .Fail(
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"has none from version {from}, and the machine is version {machine.Version}."
                        )
                    );
        foreach (var from in machine.Migrations.Keys.Where(v => v >= machine.Version))
            throw m["migrations"]
                [from.ToString(System.Globalization.CultureInfo.InvariantCulture)]
                .Fail(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"steps from version {from}, and the machine is version {machine.Version}."
                    )
                );
    }

    /// <summary>The input field an effect's receipt reaches its trigger in.</summary>
    internal const string ReceiptField = "receipt";

    /// <summary>The custom rule and reduction names a rule or reduction holds, wherever they nest.</summary>
    internal static void CustomNames(JsonNode? node, ISet<string> rules, ISet<string> reductions)
    {
        switch (node)
        {
            case JsonObject o:
                if (IsCustom(o, "rule"))
                    rules.Add(o["name"].NotNull().GetValue<string>());
                if (IsCustom(o, "reduce"))
                    reductions.Add(o["name"].NotNull().GetValue<string>());
                foreach (var (_, value) in o)
                    CustomNames(value, rules, reductions);
                break;
            case JsonArray a:
                foreach (var item in a)
                    CustomNames(item, rules, reductions);
                break;
        }
    }

    private static bool IsCustom(JsonObject o, string key) =>
        o[key] is JsonValue v
        && v.GetValueKind() == System.Text.Json.JsonValueKind.String
        && string.Equals(v.GetValue<string>(), "custom", StringComparison.Ordinal)
        && o["name"] is JsonValue n
        && n.GetValueKind() == System.Text.Json.JsonValueKind.String;

    /// <summary>Where a phrase names the machine it is about: <c>places {subject}</c>.</summary>
    internal const string SubjectSlot = "subject";

    // A phrase as the step it makes, for comparing: {subject} is the machine's noun.
    private static string Said(string phrase, GlossaryMachine machine) =>
        phrase.Replace($"{{{SubjectSlot}}}", $"{{{machine.Reference}}}", StringComparison.Ordinal);

    private static At ReferenceAt(At m, GlossaryMachine machine) =>
        m[machine.IsSystem ? "name" : "noun"];

    private static readonly HashSet<string> FirstPersonWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "i",
        "me",
        "my",
        "mine",
        "myself",
    };

    private static void FirstPerson(At where, string phrase)
    {
        foreach (var word in phrase.Split(' ', '\'', '\u2019', ',', '.', '!', '?'))
            if (FirstPersonWords.Contains(word))
                throw where.Fail(
                    $"'{phrase}' speaks as '{word}'. Features name their people ('Ada places her order'), so a "
                        + "glossary phrase is written without one."
                );
    }

    private static IEnumerable<(At, string)> AllPhrases(At m, GlossaryMachine machine)
    {
        foreach (var other in OtherPhrases(m, machine))
            yield return other;
        foreach (var trigger in machine.Triggers.Values)
            yield return (m["triggers"][trigger.Name]["phrase"], trigger.Phrase);
        foreach (var phrase in machine.Links.Keys)
            yield return (m["links"][phrase], phrase);
    }

    private static IEnumerable<(At, string)> OtherPhrases(At m, GlossaryMachine machine)
    {
        yield return (ReferenceAt(m, machine), machine.Reference);
        if (machine.Start is { } start)
            yield return (m["start"], start);
        foreach (var (state, phrase) in machine.States)
            yield return (m["states"][state], phrase);
        foreach (var guard in machine.Guards.Values)
        {
            if (guard.Holds is { } holds)
                yield return (m["guards"][guard.Name]["holds"], holds);
            if (guard.Fails is { } fails)
                yield return (m["guards"][guard.Name]["fails"], fails);
        }
        foreach (var invoke in machine.Invokes.Values)
        foreach (var phrase in invoke.Outcomes.Keys)
            yield return (m["invokes"][invoke.State]["outcomes"][phrase], phrase);
    }

    private static void Distinct(At at, IReadOnlyList<string> names)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < names.Count; i++)
            if (!seen.Add(names[i]))
                throw at[i]["name"].Fail($"repeats the field '{names[i]}'.");
    }

    /// <summary>The <c>{name}</c> placeholders of a trigger's phrase, refusing a brace that does not close one.</summary>
    internal static IEnumerable<string> Placeholders(At at, string phrase)
    {
        var names = new List<string>();
        var rest = phrase;
        while (true)
        {
            var open = rest.IndexOf('{', StringComparison.Ordinal);
            var close = rest.IndexOf('}', StringComparison.Ordinal);
            if (open < 0 && close < 0)
                return names;
            if (open < 0 || close < open)
                throw at.Fail("has a '}' that closes nothing.");
            var end = rest.IndexOf('}', open);
            if (end < 0)
                throw at.Fail("has a '{' that is never closed.");
            var name = rest[(open + 1)..end];
            if (!Placeholder.IsMatch(name))
                throw at.Fail($"'{{{name}}}' is not a placeholder: a field name in braces.");
            names.Add(name);
            rest = rest[(end + 1)..];
        }
    }

    [GeneratedRegex(
        @"\A[A-Za-z_][A-Za-z0-9_]*\z",
        RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex Placeholder { get; }
}
