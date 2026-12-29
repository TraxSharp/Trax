using System.Globalization;
using System.Text.Json.Nodes;
using Trax.Core.Extensions;

namespace Trax.StateMachine.Gherkin.Lexical;

/// <summary>
/// Turns a parsed lexicon into the glossary it means (<c>conformance/glossary.schema.json</c>, version 1), filling in
/// what the lexicon implies: a machine's noun from its id, its context from what writes it, a train's full name, its
/// input wiring by name, each done outcome's reduction and example. Every key written records the line it came from,
/// so a problem the glossary reader or derivation finds later is reported at that line.
/// </summary>
internal sealed class LexiconElaborator
{
    private const string Owner = "$owner";

    private readonly LxDoc _doc;
    private readonly Func<string, TrainShape>? _trains;
    private readonly List<LexProblem> _problems = [];
    private readonly Dictionary<string, int> _lines = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LxConstant> _constants = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LxType> _types = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LxMachine> _machines = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LxDecision> _decisions = new(StringComparer.Ordinal);

    // Each state's context shapes, its own or its machine's, by "<machine>/<state>".
    private readonly Dictionary<string, Dictionary<string, JsonObject>> _stateShapes = new(
        StringComparer.Ordinal
    );
    private string _machine = "";

    private LexiconElaborator(LxDoc doc, Func<string, TrainShape>? trains)
    {
        _doc = doc;
        _trains = trains;
    }

    internal static (
        JsonObject Glossary,
        IReadOnlyDictionary<string, int> Lines,
        List<LexProblem> Problems
    ) Elaborate(LxDoc doc, Func<string, TrainShape>? trains)
    {
        var elaborator = new LexiconElaborator(doc, trains);
        var glossary = elaborator.Root();
        return (glossary, elaborator._lines, elaborator._problems);
    }

    private void Problem(int line, string message) => _problems.Add(new LexProblem(line, message));

    private void Map(string pointer, int line)
    {
        if (line > 0)
            _lines[pointer] = line;
    }

    private static string P(string parent, string key) =>
        $"{parent}/{key.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal)}";

    // A name defined twice names both lines.
    private bool Once<T>(
        Dictionary<string, T> seen,
        string name,
        T value,
        int line,
        Func<T, int> lineOf,
        string what
    )
    {
        if (seen.TryGetValue(name, out var earlier))
        {
            Problem(
                line,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{what} '{name}' is already defined at line {lineOf(earlier)}."
                )
            );
            return false;
        }
        seen[name] = value;
        return true;
    }

    private JsonObject Root()
    {
        var root = new JsonObject();
        if (_doc.Version is null)
            Problem(1, "a lexicon starts with 'Version: 1'.");
        else if (_doc.Version != 1)
            Problem(
                _doc.VersionLine,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"'Version: {_doc.Version}' is not one this reader reads; it reads version 1."
                )
            );
        root["version"] = 1;
        Map("/version", _doc.VersionLine);

        foreach (var constant in _doc.Constants)
            Once(_constants, constant.Name, constant, constant.Line, c => c.Line, "the constant");
        foreach (var constant in _constants.Values)
            Resolve(constant);
        DefineTypes();

        var actors = Actors();
        root["actors"] = actors;
        Map("/actors", 1);

        AddDecisions(root);

        foreach (var machine in _doc.Machines)
            Once(_machines, machine.Id, machine, machine.Line, m => m.Line, "the machine");
        var machines = new JsonObject();
        foreach (var machine in _machines.Values)
            machines[machine.Id] = Machine(machine);
        if (_doc.Machines.Count == 0)
            Problem(0, "a lexicon names at least one machine: 'Machine: <id>'.");
        root["machines"] = machines;
        Map("/machines", 1);
        foreach (var decision in _decisions.Values)
            if (
                !_doc.Machines.Exists(m =>
                    m.Decides.Exists(d =>
                        string.Equals(d.Decision, decision.Id, StringComparison.Ordinal)
                    )
                )
            )
                Problem(
                    decision.Line,
                    $"the decision '{decision.Id}' is made by no machine: add 'Decides: {decision.Id} in <State>' to one, or remove it."
                );

        if (_doc.Views.Count > 0)
        {
            var views = new JsonObject();
            var seen = new Dictionary<string, LxView>(StringComparer.Ordinal);
            foreach (var view in _doc.Views)
                if (Once(seen, view.Name, view, view.Line, v => v.Line, "the view"))
                    views[view.Name] = View(view);
            root["views"] = views;
        }
        return root;
    }

    private void DefineTypes()
    {
        foreach (var type in _doc.Types)
        {
            if (!Once(_types, type.Name, type, type.Line, t => t.Line, "the type"))
                continue;
            if ((type.Values is null) == (type.Has.Count == 0))
                Problem(
                    type.Line,
                    $"the type '{type.Name}' is a list of values ('Values:') or a record ('Has:' lines), one or the other."
                );
            if (type.Values is { } values)
                for (var i = 0; i < values.Count; i++)
                    if (values.IndexOf(values[i]) != i)
                        Problem(type.ValuesLine, $"'{values[i]}' is one of the values twice.");
        }
    }

    private JsonObject Actors()
    {
        var actors = new JsonObject();
        var actorLines = new Dictionary<string, LxActor>(StringComparer.Ordinal);
        foreach (var actor in _doc.Actors)
        {
            if (!Once(actorLines, actor.Name, actor, actor.Line, a => a.Line, "the actor"))
                continue;
            var at = P("/actors", actor.Name);
            Map(at, actor.Line);
            Map(P(at, "noun"), actor.Line);
            var json = new JsonObject { ["noun"] = actor.Noun };
            if (actor.Roles is not null && actor.AnyLine != 0)
                Problem(
                    Math.Max(actor.AnyLine, actor.RolesLine),
                    "'Any signed-in' and 'Roles:' are refused beside each other: an actor holds roles, or is any signed-in caller."
                );
            else if (actor.Roles is null && actor.AnyLine == 0)
                Problem(
                    actor.Line,
                    $"the actor '{actor.Name}' says who it is: 'Roles: <role>' or 'Any signed-in'."
                );
            if (actor.Roles is { } roles)
            {
                json["roles"] = Strings(roles);
                Map(P(at, "roles"), actor.RolesLine);
            }
            if (actor.AnyLine != 0)
            {
                json["anyAuthenticated"] = true;
                Map(P(at, "anyAuthenticated"), actor.AnyLine);
            }
            actors[actor.Name] = json;
        }
        if (_doc.Actors.Count == 0)
            Problem(0, "a lexicon names at least one actor: 'Actor: <name> \"<noun>\"'.");
        return actors;
    }

    // Each constant's value with every name in it followed to a value, once. A name that is no constant, or one that
    // comes back round to itself, is a problem at the constant's line, and the constant has no value.
    private readonly Dictionary<string, LxValue?> _resolved = new(StringComparer.Ordinal);

    private LxValue? Resolve(LxConstant constant)
    {
        if (_resolved.TryGetValue(constant.Name, out var done))
            return done;
        var seen = new List<string> { constant.Name };
        var value = constant.Value;
        while (value is LxRef r)
        {
            if (!_constants.TryGetValue(r.Name, out var next))
            {
                Problem(constant.Line, $"'{r.Name}' is not a constant; a text value is quoted.");
                value = null;
                break;
            }
            if (seen.Contains(next.Name))
            {
                Problem(
                    constant.Line,
                    $"'{constant.Name}' refers to itself through {string.Join(", ", seen.Skip(1).Append(next.Name).Select(n => $"'{n}'"))}."
                );
                value = null;
                break;
            }
            seen.Add(next.Name);
            value = next.Value;
        }
        if (value is not null && Contains(value))
        {
            Problem(
                constant.Line,
                $"'{constant.Name}' holds a name in a list; a constant's list holds values."
            );
            value = null;
        }
        _resolved[constant.Name] = value;
        return value;
    }

    private static bool Contains(LxValue value) =>
        value is LxList list && list.Items.Any(i => i is LxRef || Contains(i));

    private static JsonArray Strings(IEnumerable<string> items) =>
        new(items.Select(i => (JsonNode?)JsonValue.Create(i)).ToArray());

    // ---------------------------------------------------------------- machines

    private sealed record Writer(string Field, JsonObject? Shape, int Line);

    private JsonObject Machine(LxMachine m)
    {
        var at = P("/machines", m.Id);
        Map(at, m.Line);
        _machine = m.Id;
        var json = new JsonObject();
        var owned = m.OwnedBy is not null;
        var system = m.SystemLine != 0;
        AddOwner(json, m, at, owned, system);
        var reference = m.Noun ?? m.Id.Replace('-', ' ');
        json[owned || !system ? "noun" : "name"] = reference;
        Map(P(at, owned || !system ? "noun" : "name"), m.Line);
        AddVersionAndStart(json, m, at);
        if (m.States.Count == 0)
            Problem(m.Line, $"the machine '{m.Id}' has no 'State:' lines.");
        json["initial"] = m.Initial ?? m.States.FirstOrDefault()?.Name ?? "";
        Map(P(at, "initial"), m.Initial is null ? m.Line : m.InitialLine);

        // Outputs first: what a train returns is what Stores: and the context read.
        var outputs = new Dictionary<LxRuns, (JsonArray Fields, JsonArray? Inputs)>();
        foreach (var runs in m.Runs)
            outputs[runs] = TrainFields(runs);

        var context = Context(m, outputs);
        AddContext(json, m, at, context);
        var shapes = context.ToDictionary(c => c.Name, c => c.Json, StringComparer.Ordinal);

        AddInitialContext(json, m, at, shapes);

        AddStates(json, m, at, shapes);

        AddTriggers(json, m, at, shapes);
        AddGuards(json, m, at, shapes);
        AddInvokes(json, m, at, outputs, shapes);
        AddLinks(json, m, at);
        if (m.DifferentialLine != 0)
        {
            json["differential"] = true;
            Map(P(at, "differential"), m.DifferentialLine);
        }
        AddHandlers(json, m, at, shapes);
        AddMigrations(json, m, at);
        if (m.Migrations.Count == 0)
            Map(P(at, "migrations"), m.VersionLine == 0 ? m.Line : m.VersionLine);
        return json;
    }

    private void AddOwner(JsonObject json, LxMachine m, string at, bool owned, bool system)
    {
        if (owned && system)
            Problem(
                Math.Max(m.OwnedLine, m.SystemLine),
                "'System' and 'Owned by:' are refused beside each other: a machine is owned by actors, or by the system."
            );
        else if (!owned && !system)
            Problem(
                m.Line,
                $"the machine '{m.Id}' says who owns it: 'Owned by: <actor>', or 'System'."
            );
        if (owned)
        {
            json["ownedBy"] = m.OwnedBy.NotNull().Count == 1 ? m.OwnedBy[0] : Strings(m.OwnedBy);
            Map(P(at, "ownedBy"), m.OwnedLine);
        }
        if (m.ReadBy is { } readBy)
        {
            json["readBy"] = Strings(readBy);
            Map(P(at, "readBy"), m.ReadByLine);
        }
        else if (system)
        {
            json["system"] = m.KeyedBy is { } keyed
                ? new JsonObject { ["keyedBy"] = Strings(keyed) }
                : m.SystemAt ?? $"{m.Id}/main";
            Map(P(at, "system"), m.SystemLine);
        }
    }

    private void AddVersionAndStart(JsonObject json, LxMachine m, string at)
    {
        if (m.Version is { } version)
        {
            json["version"] = version;
            Map(P(at, "version"), m.VersionLine);
        }
        if (m.Start is { } start)
        {
            json["start"] = start;
            Map(P(at, "start"), m.StartLine);
        }
    }

    private void AddContext(JsonObject json, LxMachine m, string at, List<ContextField> context)
    {
        if (context.Count > 0)
        {
            json["context"] = new JsonArray(context.Select(c => (JsonNode?)c.Json).ToArray());
            Map(P(at, "context"), m.Context.FirstOrDefault()?.Line ?? m.Line);
            for (var i = 0; i < context.Count; i++)
                Map(
                    P(
                        P(at, "context"),
                        i.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    ),
                    context[i].Line
                );
        }
    }

    private void AddInitialContext(
        JsonObject json,
        LxMachine m,
        string at,
        Dictionary<string, JsonObject> shapes
    )
    {
        if (m.StartsWith is { } starts)
        {
            json["initialContext"] = Assigned(starts, shapes, "a context field", m.StartsWithLine);
            Map(P(at, "initialContext"), m.StartsWithLine);
        }
    }

    private void AddStates(
        JsonObject json,
        LxMachine m,
        string at,
        Dictionary<string, JsonObject> shapes
    )
    {
        var states = new JsonObject();
        var stateLines = new Dictionary<string, LxState>(StringComparer.Ordinal);
        foreach (var state in m.States)
            if (Once(stateLines, state.Name, state, state.Line, s => s.Line, "the state"))
                states[state.Name] = State(P(P(at, "states"), state.Name), state, shapes);
        json["states"] = states;
        Map(P(at, "states"), m.States.FirstOrDefault()?.Line ?? m.Line);
    }

    private void AddTriggers(
        JsonObject json,
        LxMachine m,
        string at,
        Dictionary<string, JsonObject> shapes
    )
    {
        if (m.Triggers.Count > 0)
        {
            var triggers = new JsonObject();
            var seen = new Dictionary<string, LxTrigger>(StringComparer.Ordinal);
            foreach (var trigger in m.Triggers)
                if (Once(seen, trigger.Name, trigger, trigger.Line, t => t.Line, "the trigger"))
                    triggers[trigger.Name] = Trigger(
                        P(P(at, "triggers"), trigger.Name),
                        trigger,
                        shapes
                    );
            json["triggers"] = triggers;
        }
    }

    private void AddGuards(
        JsonObject json,
        LxMachine m,
        string at,
        Dictionary<string, JsonObject> shapes
    )
    {
        if (m.Guards.Count > 0)
        {
            var guards = new JsonObject();
            var seen = new Dictionary<string, LxGuard>(StringComparer.Ordinal);
            foreach (var guard in m.Guards)
                if (Once(seen, guard.Name, guard, guard.Line, g => g.Line, "the guard"))
                    guards[guard.Name] = Guard(P(P(at, "guards"), guard.Name), guard, shapes);
            json["guards"] = guards;
        }
    }

    private void AddInvokes(
        JsonObject json,
        LxMachine m,
        string at,
        Dictionary<LxRuns, (JsonArray Fields, JsonArray? Inputs)> outputs,
        Dictionary<string, JsonObject> shapes
    )
    {
        if (m.Runs.Count == 0 && m.Spawns.Count == 0 && m.Decides.Count == 0)
            return;
        var invokes = new JsonObject();
        // The line of the Runs: or Decides: that each state's invoke came from, and whether it ran a train.
        var seen = new Dictionary<string, (int Line, bool Runs)>(StringComparer.Ordinal);
        var phrases = new Dictionary<string, int>(StringComparer.Ordinal);
        var blocks = m
            .Runs.Concat(m.Spawns)
            .Select(r => (r.State, r.Line, Runs: (LxRuns?)r, Decides: (LxDecides?)null))
            .Concat(
                m.Decides.Select(d =>
                    (d.State, d.Line, Runs: (LxRuns?)null, Decides: (LxDecides?)d)
                )
            )
            .OrderBy(b => b.Line);
        foreach (var (state, line, runs, decides) in blocks)
        {
            if (seen.TryGetValue(state, out var earlier))
            {
                Problem(
                    line,
                    runs is not null && earlier.Runs
                        ? string.Create(
                            CultureInfo.InvariantCulture,
                            $"{state} already runs a train, at line {earlier.Line}; a state runs one."
                        )
                        : string.Create(
                            CultureInfo.InvariantCulture,
                            $"{state} already runs a train or makes a decision, at line {earlier.Line}; a state does one."
                        )
                );
                continue;
            }
            seen[state] = (line, runs is not null);
            var p = P(P(at, "invokes"), state);
            invokes[state] =
                runs is { Spawns: true } ? Spawn(p, runs, shapes, phrases)
                : runs is not null ? Invoke(p, m, runs, outputs[runs], shapes, phrases)
                : Decides(p, decides.NotNull(), shapes, phrases);
        }
        json["invokes"] = invokes;
    }

    private void AddLinks(JsonObject json, LxMachine m, string at)
    {
        if (m.Links.Count > 0)
        {
            var links = new JsonObject();
            var seen = new Dictionary<string, LxLink>(StringComparer.Ordinal);
            foreach (var link in m.Links)
                if (Once(seen, link.Phrase, link, link.Line, l => l.Line, "the link"))
                {
                    var l = P(P(at, "links"), link.Phrase);
                    Map(l, link.Line);
                    links[link.Phrase] = new JsonObject
                    {
                        ["machine"] = link.Machine,
                        ["field"] = link.Field,
                    };
                }
            json["links"] = links;
        }
    }

    private void AddRules(JsonObject json, LxMachine m, string at)
    {
        if (m.Rules.Count > 0)
        {
            var rules = new JsonObject();
            var seen = new Dictionary<string, LxHandler>(StringComparer.Ordinal);
            foreach (var rule in m.Rules)
                if (Once(seen, rule.Name, rule, rule.Line, r => r.Line, "the rule"))
                {
                    Map(P(P(at, "rules"), rule.Name), rule.Line);
                    rules[rule.Name] = new JsonObject
                    {
                        ["type"] = rule.Type,
                        ["example"] = rule.RuleExample,
                    };
                }
            json["rules"] = rules;
            Map(P(at, "rules"), m.Rules[0].Line);
        }
    }

    private void AddReductions(
        JsonObject json,
        LxMachine m,
        string at,
        Dictionary<string, JsonObject> shapes
    )
    {
        if (m.Reductions.Count > 0)
        {
            var reductions = new JsonObject();
            var seen = new Dictionary<string, LxHandler>(StringComparer.Ordinal);
            foreach (var reduction in m.Reductions)
                if (
                    Once(
                        seen,
                        reduction.Name,
                        reduction,
                        reduction.Line,
                        r => r.Line,
                        "the reduction"
                    )
                )
                {
                    Map(P(P(at, "reductions"), reduction.Name), reduction.Line);
                    reductions[reduction.Name] = new JsonObject
                    {
                        ["type"] = reduction.Type,
                        ["example"] = Assigned(
                            reduction.ReductionExample.NotNull(),
                            shapes,
                            "a context field",
                            reduction.Line
                        ),
                    };
                }
            json["reductions"] = reductions;
            Map(P(at, "reductions"), m.Reductions[0].Line);
        }
    }

    // The C# classes the machine binds names to: custom rules, custom reductions and lookups. A problem with one the
    // machine has none of is reported at the machine's line.
    private void AddHandlers(
        JsonObject json,
        LxMachine m,
        string at,
        Dictionary<string, JsonObject> shapes
    )
    {
        AddRules(json, m, at);
        AddReductions(json, m, at, shapes);
        AddLookups(json, m, at);
        if (m.Rules.Count == 0)
            Map(P(at, "rules"), m.Line);
        if (m.Reductions.Count == 0)
            Map(P(at, "reductions"), m.Line);
        if (m.Lookups.Count == 0)
            Map(P(at, "lookups"), m.Line);
    }

    private void AddLookups(JsonObject json, LxMachine m, string at)
    {
        if (m.Lookups.Count == 0)
            return;
        var lookups = new JsonObject();
        var seen = new Dictionary<string, LxLookup>(StringComparer.Ordinal);
        foreach (var lookup in m.Lookups)
            if (Once(seen, lookup.Name, lookup, lookup.Line, l => l.Line, "the lookup"))
            {
                Map(P(P(at, "lookups"), lookup.Name), lookup.Line);
                var entry = lookup.From is { } from
                    ? new JsonObject { ["from"] = Strings(from) }
                    : new JsonObject { ["type"] = lookup.Type };
                // A lookup's example has no field to type it: it is whatever the lookup returns.
                entry["example"] = Untyped(lookup.Example);
                lookups[lookup.Name] = entry;
            }
        json["lookups"] = lookups;
        Map(P(at, "lookups"), m.Lookups[0].Line);
    }

    private void AddMigrations(JsonObject json, LxMachine m, string at)
    {
        if (m.Migrations.Count > 0)
        {
            var migrations = new JsonObject();
            var seen = new Dictionary<string, LxMigration>(StringComparer.Ordinal);
            foreach (var migration in m.Migrations.OrderBy(x => x.From))
            {
                var from = migration.From.ToString(
                    System.Globalization.CultureInfo.InvariantCulture
                );
                if (migration.From < 1)
                {
                    Problem(migration.Line, "a migration steps from version 1 or later.");
                    continue;
                }
                if (
                    Once(
                        seen,
                        from,
                        migration,
                        migration.Line,
                        x => x.Line,
                        "the migration from version"
                    )
                )
                {
                    Map(P(P(at, "migrations"), from), migration.Line);
                    migrations[from] = migration.Type;
                }
            }
            json["migrations"] = migrations;
            Map(P(at, "migrations"), m.Migrations[0].Line);
        }
    }

    private sealed record ContextField(string Name, JsonObject Json, int Line);

    // The machine's context: each field a Context: line declares, in the order written, then each field something
    // writes and no line declares, sorted by name. A field is non-null unless a Context: line says it may be empty.
    private List<ContextField> Context(
        LxMachine m,
        Dictionary<LxRuns, (JsonArray Fields, JsonArray? Inputs)> outputs
    )
    {
        var declared = new Dictionary<string, (LxField Field, JsonObject Json)>(
            StringComparer.Ordinal
        );
        var partial = new Dictionary<string, LxField>(StringComparer.Ordinal);
        var order = new List<string>();
        Declare(m, declared, partial, order);

        var writers = Writers(m, outputs);

        var inferred = Infer(writers, declared);

        var fields = order
            .Select(n => new ContextField(n, declared[n].Json, declared[n].Field.Line))
            .ToList();
        foreach (
            var (name, (shape, line)) in inferred.OrderBy(kv => kv.Key, StringComparer.Ordinal)
        )
        {
            if (shape is null)
            {
                Problem(
                    line,
                    $"nothing says what '{name}' is: declare it, 'Context: {name} is a <type>'."
                );
                continue;
            }
            var json = new JsonObject { ["name"] = name };
            foreach (var (key, value) in shape)
                if (key is not ("name" or "nullable" or "constraints" or "minimum" or "maximum"))
                    json[key] = value?.DeepClone();
            json["nullable"] = partial.ContainsKey(name);
            json["constraints"] = new JsonArray();
            fields.Add(
                new ContextField(name, json, partial.TryGetValue(name, out var p) ? p.Line : line)
            );
        }
        foreach (var (name, field) in partial)
            if (!inferred.ContainsKey(name))
                Problem(
                    field.Line,
                    $"nothing writes '{name}', so declare what it is: 'Context: {name} is a <type>, may be empty'."
                );
        return fields;
    }

    private void Declare(
        LxMachine m,
        Dictionary<string, (LxField Field, JsonObject Json)> declared,
        Dictionary<string, LxField> partial,
        List<string> order
    )
    {
        foreach (var field in m.Context)
        {
            if (declared.TryGetValue(field.Name, out var d) || partial.ContainsKey(field.Name))
            {
                var line = declared.TryGetValue(field.Name, out d)
                    ? d.Field.Line
                    : partial[field.Name].Line;
                Problem(
                    field.Line,
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"the context field '{field.Name}' is already given at line {line}."
                    )
                );
                continue;
            }
            if (field.Type is null)
                partial[field.Name] = field;
            else
            {
                declared[field.Name] = (field, Field(field, "context"));
                order.Add(field.Name);
            }
        }
    }

    private List<Writer> Writers(
        LxMachine m,
        Dictionary<LxRuns, (JsonArray Fields, JsonArray? Inputs)> outputs
    )
    {
        // What each write says the field is.
        var writers = new List<Writer>();
        foreach (var trigger in m.Triggers)
        {
            if (trigger.Reduce?.Steps is not { } steps)
                continue;
            var inputs = trigger.Input.ToDictionary(f => f.Name, f => f, StringComparer.Ordinal);
            foreach (var set in steps)
                writers.Add(
                    new Writer(
                        set.Field,
                        set.Value is LxRef r && inputs.TryGetValue(r.Name, out var input)
                            ? Field(input, "input")
                            : LiteralShape(set.Value),
                        set.Line
                    )
                );
        }
        foreach (var runs in m.Runs)
        {
            var output = outputs[runs].Fields;
            // A store of something the train does not return is reported once, where the invoke is read.
            foreach (var store in runs.Stores.Where(s => OutputField(output, s.Output) is not null))
                writers.Add(
                    new Writer(store.Context, OutputField(output, store.Output), store.Line)
                );
            foreach (var set in runs.Sets)
                writers.Add(
                    new Writer(
                        set.Field,
                        set.Value is LxRef r && OutputField(output, r.Name) is { } shape
                            ? shape
                            : LiteralShape(set.Value),
                        set.Line
                    )
                );
        }
        return writers;
    }

    private Dictionary<string, (JsonObject? Shape, int Line)> Infer(
        List<Writer> writers,
        Dictionary<string, (LxField Field, JsonObject Json)> declared
    )
    {
        var inferred = new Dictionary<string, (JsonObject? Shape, int Line)>(
            StringComparer.Ordinal
        );
        foreach (var writer in writers)
        {
            if (declared.TryGetValue(writer.Field, out var d))
            {
                if (writer.Shape is { } shape && !SameType(d.Json, shape))
                    Problem(
                        writer.Line,
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"'{writer.Field}' is declared {Describe(d.Json)} at line {d.Field.Line}, and this writes {Describe(shape)}."
                        )
                    );
                continue;
            }
            if (!inferred.TryGetValue(writer.Field, out var known) || known.Shape is null)
                inferred[writer.Field] = (writer.Shape, known.Line == 0 ? writer.Line : known.Line);
            else if (writer.Shape is { } shape && !SameType(known.Shape, shape))
                Problem(
                    writer.Line,
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"'{writer.Field}' is {Describe(known.Shape)} where line {known.Line} writes it, and this writes {Describe(shape)}."
                    )
                );
        }
        return inferred;
    }

    private static JsonObject? OutputField(JsonArray output, string name) =>
        output
            .OfType<JsonObject>()
            .FirstOrDefault(f =>
                string.Equals(f["name"]?.GetValue<string>(), name, StringComparison.Ordinal)
            );

    // A Returns: field agrees with the record's when it has the same type, format, nullability and values. The record's
    // numeric bounds are its CLR type's, which no lexicon restates, so they are not compared.
    private static bool SameField(JsonObject written, JsonObject reflected) =>
        SameType(written, reflected)
        && (written["nullable"]?.GetValue<bool>() ?? false)
            == (reflected["nullable"]?.GetValue<bool>() ?? false)
        && Values(written).SetEquals(Values(reflected));

    private static HashSet<string> Values(JsonObject shape) =>
        (shape["enum"] as JsonArray ?? [])
            .Select(v => v.NotNull().GetValue<string>())
            .ToHashSet(StringComparer.Ordinal);

    private static string Said(JsonObject shape) =>
        Describe(shape)
        + (shape["nullable"]?.GetValue<bool>() == true ? ", may be empty" : "")
        + (
            shape["enum"] is JsonArray values
                ? ", one of " + string.Join(", ", values.Select(v => $"\"{v}\""))
                : ""
        );

    private static bool SameType(JsonObject a, JsonObject b) =>
        string.Equals(
            a["type"]?.GetValue<string>(),
            b["type"]?.GetValue<string>(),
            StringComparison.Ordinal
        )
        && string.Equals(
            a["format"]?.GetValue<string>(),
            b["format"]?.GetValue<string>(),
            StringComparison.Ordinal
        );

    private static string Describe(JsonObject shape)
    {
        var type = shape["type"]?.GetValue<string>();
        var format = shape["format"]?.GetValue<string>();
        return format is not null ? $"a {format}"
            : type is "integer" or "array" or "object"
                ? $"an {(string.Equals(type, "array", StringComparison.Ordinal) ? "list" : type)}".Replace(
                    "an list",
                    "a list",
                    StringComparison.Ordinal
                )
            : $"a {type}";
    }

    // The shape a literal says its field has, or null when it says nothing (nothing, an empty list, a list of mixed
    // items). A constant says what its value says.
    private JsonObject? LiteralShape(LxValue value)
    {
        switch (value)
        {
            case LxText:
                return new JsonObject { ["type"] = "string" };
            case LxBool:
                return new JsonObject { ["type"] = "boolean" };
            case LxNumber n:
                return new JsonObject
                {
                    ["type"] = double.IsInteger(n.Number) ? "integer" : "number",
                };
            case LxList { Items.Count: > 0 } list when list.Items.All(i => i is LxText):
                return new JsonObject
                {
                    ["type"] = "array",
                    ["values"] = new JsonObject { ["type"] = "string", ["nullable"] = false },
                };
            case LxRef r when _constants.TryGetValue(r.Name, out var constant):
                return Resolve(constant) is { } resolved ? LiteralShape(resolved) : null;
            default:
                return null;
        }
    }

    private JsonNode State(string at, LxState state, Dictionary<string, JsonObject> shapes)
    {
        Map(at, state.Line);
        Map(P(at, "phrase"), state.Line);
        if (
            !state.Committed
            && state.Requires is null
            && state.Context is null
            && state.Ends is null
        )
            return JsonValue.Create(state.Phrase).NotNull();
        var json = new JsonObject { ["phrase"] = state.Phrase };
        if (state.Ends is { } ends)
        {
            json["ends"] = ends;
            Map(P(at, "ends"), state.Line);
        }
        if (state.Committed)
        {
            json["committed"] = true;
            Map(P(at, "committed"), state.Line);
        }
        Dictionary<string, JsonObject> own = shapes;
        _stateShapes[$"{_machine}/{state.Name}"] = shapes;
        if (state.Context is { } context)
        {
            var seen = new Dictionary<string, LxField>(StringComparer.Ordinal);
            var fields = new JsonArray();
            own = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
            foreach (var field in context)
                if (Once(seen, field.Name, field, field.Line, f => f.Line, "the context field"))
                {
                    var json1 = Field(field, "context");
                    Map(
                        P(
                            P(at, "context"),
                            fields.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        ),
                        field.Line
                    );
                    fields.Add(json1);
                    own[field.Name] = json1;
                }
            json["context"] = fields;
            Map(P(at, "context"), context[0].Line);
            _stateShapes[$"{_machine}/{state.Name}"] = own;
        }
        if (state.Requires is { } requires)
        {
            json["requires"] = Rule(requires, "context", own, what: null);
            Map(P(at, "requires"), requires.Line);
        }
        return json;
    }

    private JsonObject Trigger(string at, LxTrigger trigger, Dictionary<string, JsonObject> context)
    {
        Map(at, trigger.Line);
        Map(P(at, "phrase"), trigger.Line);
        var json = new JsonObject { ["phrase"] = trigger.Phrase };
        var inputs = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        if (trigger.Input.Count > 0)
        {
            var fields = new JsonArray();
            var seen = new Dictionary<string, LxField>(StringComparer.Ordinal);
            foreach (var field in trigger.Input)
                if (Once(seen, field.Name, field, field.Line, f => f.Line, "the input field"))
                {
                    var f = Field(field, "input");
                    Map(
                        P(
                            P(at, "input"),
                            fields.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        ),
                        field.Line
                    );
                    fields.Add(f);
                    inputs[field.Name] = f;
                }
            json["input"] = fields;
            Map(P(at, "input"), trigger.Input[0].Line);
        }
        if (trigger.Reduce is { } reduce)
        {
            json["reduce"] = Reduction(reduce, inputs, context, "the trigger's input");
            Map(P(at, "reduce"), reduce.Line);
        }
        if (trigger.Effect is { } effect)
        {
            var e = new JsonObject { ["type"] = effect.Type };
            if (effect.KeyPrefix is not null)
                e["keyPrefix"] = effect.KeyPrefix;
            e["example"] = effect.Example;
            json["effect"] = e;
            Map(P(at, "effect"), effect.Line);
        }
        if (trigger.Guard is { } guard)
        {
            json["guard"] = guard;
            Map(P(at, "guard"), trigger.GuardLine);
        }
        AddWho(at, trigger, json);
        return json;
    }

    // The guards a trigger also needs after its guard, and the actors who move another owner's instance with it.
    private void AddWho(string at, LxTrigger trigger, JsonObject json)
    {
        if (trigger.Checks.Count > 0)
        {
            json["checks"] = new JsonArray(
                trigger.Checks.Select(c => (JsonNode)JsonValue.Create(c.Name)).ToArray()
            );
            Map(P(at, "checks"), trigger.Checks[0].Line);
            for (var i = 0; i < trigger.Checks.Count; i++)
                Map(
                    P(P(at, "checks"), i.ToString(CultureInfo.InvariantCulture)),
                    trigger.Checks[i].Line
                );
        }
        if (trigger.MovedBy is { } movedBy)
        {
            json["movedBy"] = Strings(movedBy);
            Map(P(at, "movedBy"), trigger.MovedByLine);
        }
    }

    // A reduction: set steps from a field of the source (the trigger's input, the train's output), a constant or a
    // value typed by the context field it sets; or keep, clear, reset or a custom one.
    private JsonObject Reduction(
        LxReduce reduce,
        Dictionary<string, JsonObject> source,
        Dictionary<string, JsonObject> context,
        string what
    )
    {
        if (string.Equals(reduce.Kind, "custom", StringComparison.Ordinal))
            return new JsonObject { ["reduce"] = "custom", ["name"] = reduce.Name };
        if (reduce.Steps is not { } sets)
            return new JsonObject { ["reduce"] = reduce.Kind };
        return new JsonObject
        {
            ["reduce"] = "set",
            ["steps"] = Steps(sets, source, context, what),
        };
    }

    private JsonArray Steps(
        IEnumerable<LxSet> sets,
        Dictionary<string, JsonObject> source,
        Dictionary<string, JsonObject> context,
        string what
    )
    {
        var steps = new JsonArray();
        foreach (var set in sets)
        {
            JsonObject value;
            if (set.Value is LxRef r && source.ContainsKey(r.Name))
                value = new JsonObject { ["input"] = r.Name };
            else if (set.Value is LxRef unknown && !_constants.ContainsKey(unknown.Name))
            {
                Problem(set.Line, $"'{unknown.Name}' is not a field of {what}, nor a constant.");
                continue;
            }
            else
                value = new JsonObject
                {
                    ["const"] = Typed(set.Value, context.GetValueOrDefault(set.Field), set.Field),
                };
            steps.Add(new JsonObject { ["field"] = set.Field, ["value"] = value });
        }
        return steps;
    }

    private JsonObject Guard(string at, LxGuard guard, Dictionary<string, JsonObject> context)
    {
        Map(at, guard.Line);
        Map(P(at, "rule"), guard.Line);
        var json = new JsonObject();
        if (guard.Holds is not null)
        {
            json["holds"] = guard.Holds;
            Map(P(at, "holds"), guard.HoldsLine);
        }
        if (guard.Fails is not null)
        {
            json["fails"] = guard.Fails;
            Map(P(at, "fails"), guard.FailsLine);
        }
        json["rule"] = Rule(guard.Rule, "context", context, what: null);
        return json;
    }

    // ---------------------------------------------------------------- trains

    private readonly Dictionary<LxRuns, string> _trainNames = [];

    private string TrainName(LxRuns runs)
    {
        if (!_trainNames.TryGetValue(runs, out var name))
            _trainNames[runs] = name = FullTrainName(runs);
        return name;
    }

    private string FullTrainName(LxRuns runs)
    {
        if (runs.Train.Contains('.', StringComparison.Ordinal))
            return runs.Train;
        if (_doc.TrainsIn is null)
        {
            Problem(
                runs.Line,
                $"'Runs: {runs.Train}' names a train without its namespace: write its full name, or give the namespace once on a 'Trains in:' line."
            );
            return runs.Train;
        }
        return $"{_doc.TrainsIn}.I{runs.Train}Train";
    }

    // The train's output fields, from its record when the assemblies were given, else from Returns:; and its input
    // fields when the record says them.
    private (JsonArray Fields, JsonArray? Inputs) TrainFields(LxRuns runs)
    {
        var name = TrainName(runs);
        JsonArray? written = null;
        if (runs.Returns is { } returns)
        {
            var seen = new Dictionary<string, LxField>(StringComparer.Ordinal);
            written = new JsonArray(
                returns
                    .Where(f => Once(seen, f.Name, f, f.Line, x => x.Line, "the output field"))
                    .OrderBy(f => f.Name, StringComparer.Ordinal)
                    .Select(f => (JsonNode?)Field(f, "input"))
                    .ToArray()
            );
        }
        if (_trains is null)
            return (written ?? [], null);
        var shape = _trains(name);
        if (shape.Problem is { } problem)
        {
            Problem(runs.Line, problem);
            return (written ?? [], null);
        }
        var output = shape.Output.NotNull();
        if (written is not null)
        {
            CheckReturns(runs, name, written, output);
            // A Returns: line that agrees with the record is what is written, so the glossary is the same with the
            // assemblies and without them.
            return (written, shape.Input);
        }
        return ((JsonArray)output.DeepClone(), shape.Input);
    }

    private void CheckReturns(LxRuns runs, string name, JsonArray written, JsonArray output)
    {
        var record = output
            .OfType<JsonObject>()
            .ToDictionary(f => f["name"].NotNull().GetValue<string>(), StringComparer.Ordinal);
        foreach (var field in written.OfType<JsonObject>())
        {
            var n = field["name"].NotNull().GetValue<string>();
            if (!record.TryGetValue(n, out var reflected))
                Problem(
                    runs.ReturnsLine,
                    $"the train {name} returns no '{n}'; its output has {Names(record.Keys)}."
                );
            else if (!SameField(field, reflected))
                Problem(
                    runs.ReturnsLine,
                    $"the train {name} returns '{n}' as {Said(reflected)}, not {Said(field)}."
                );
        }
        foreach (
            var n in record.Keys.Where(k =>
                !written
                    .OfType<JsonObject>()
                    .Any(f =>
                        string.Equals(
                            f["name"].NotNull().GetValue<string>(),
                            k,
                            StringComparison.Ordinal
                        )
                    )
            )
        )
            Problem(
                runs.ReturnsLine,
                $"the train {name} also returns '{n}', which 'Returns:' leaves out."
            );
    }

    private static string Names(IEnumerable<string> names)
    {
        var list = names.Select(n => $"'{n}'").ToList();
        return list.Count == 0 ? "no fields" : string.Join(", ", list);
    }

    private JsonObject Invoke(
        string at,
        LxMachine m,
        LxRuns runs,
        (JsonArray Fields, JsonArray? Inputs) train,
        Dictionary<string, JsonObject> context,
        Dictionary<string, int> phrases
    )
    {
        Map(at, runs.Line);
        Map(P(at, "train"), runs.Line);
        var json = new JsonObject { ["train"] = TrainName(runs) };
        AddInvokeInput(json, at, m, runs, train, context);

        var output = train.Fields;
        var outputs = output
            .OfType<JsonObject>()
            .ToDictionary(f => f["name"].NotNull().GetValue<string>(), StringComparer.Ordinal);
        if (output.Count > 0)
        {
            json["output"] = output;
            Map(P(at, "output"), runs.Returns is null ? runs.Line : runs.ReturnsLine);
        }

        var reduce = StoredSteps(json, runs, outputs, context);

        var example = ExampleAssigns(runs, outputs);

        var outcomes = new JsonObject();
        var examples = new JsonObject();
        var own = new Dictionary<string, LxOutcome>(StringComparer.Ordinal);
        foreach (var outcome in runs.Outcomes)
        {
            if (!Once(own, outcome.Phrase, outcome, outcome.Line, o => o.Line, "the outcome"))
                continue;
            if (!NewPhrase(phrases, outcome.Phrase, outcome.Line))
                continue;
            var o = P(P(at, "outcomes"), outcome.Phrase);
            Map(o, outcome.Line);
            var json1 = OutcomeJson(
                o,
                outcome,
                runs,
                outputs,
                reduce,
                StateShapes(runs.State, context)
            );
            outcomes[outcome.Phrase] = json1;

            if (!string.Equals(outcome.Kind, "done", StringComparison.Ordinal) || output.Count == 0)
                continue;
            var values = ExampleValues(outcome, outputs, example);
            examples[outcome.Phrase] = values;
            Map(P(P(at, "examples"), outcome.Phrase), outcome.Line);
        }
        AddOutcomes(json, at, runs, outcomes, examples);
        return json;
    }

    // A state that spawns a machine: the child, and where each way it ends takes the parent. The child holds no output
    // the parent reads, so an outcome's when has nothing to compare.
    private JsonObject Spawn(
        string at,
        LxRuns spawn,
        Dictionary<string, JsonObject> context,
        Dictionary<string, int> phrases
    )
    {
        Map(at, spawn.Line);
        Map(P(at, "spawns"), spawn.Line);
        var json = new JsonObject { ["spawns"] = spawn.Train };
        var outcomes = new JsonObject();
        var own = new Dictionary<string, LxOutcome>(StringComparer.Ordinal);
        foreach (var outcome in spawn.Outcomes)
        {
            if (!Once(own, outcome.Phrase, outcome, outcome.Line, o => o.Line, "the outcome"))
                continue;
            if (!NewPhrase(phrases, outcome.Phrase, outcome.Line))
                continue;
            var o = P(P(at, "outcomes"), outcome.Phrase);
            Map(o, outcome.Line);
            outcomes[outcome.Phrase] = OutcomeJson(
                o,
                outcome,
                spawn,
                new Dictionary<string, JsonObject>(StringComparer.Ordinal),
                reduce: null,
                StateShapes(spawn.State, context)
            );
        }
        AddOutcomes(json, at, spawn, outcomes, new JsonObject());
        return json;
    }

    private void AddInvokeInput(
        JsonObject json,
        string at,
        LxMachine m,
        LxRuns runs,
        (JsonArray Fields, JsonArray? Inputs) train,
        Dictionary<string, JsonObject> context
    )
    {
        var allContext = m
            .States.SelectMany(s => s.Context ?? [])
            .Select(f => f.Name)
            .Concat(context.Keys)
            .ToHashSet(StringComparer.Ordinal);

        // The input: each field written, in the order written, then each the record has and no line writes, from the
        // context field of its name or, for 'owner', from the owner.
        var input = new JsonObject();
        var inputLines = new Dictionary<string, LxInput>(StringComparer.Ordinal);
        foreach (var item in runs.Inputs)
        {
            if (!Once(inputLines, item.Field, item, item.Line, x => x.Line, "the train input"))
                continue;
            var from =
                string.Equals(item.From, item.Field, StringComparison.Ordinal)
                && string.Equals(item.Field, "owner", StringComparison.Ordinal)
                    ? Owner
                    : item.From;
            input[item.Field] = from;
            Map(P(P(at, "input"), item.Field), item.Line);
        }
        if (train.Inputs is { } record)
        {
            var names = record
                .OfType<JsonObject>()
                .Select(f => f["name"].NotNull().GetValue<string>())
                .ToList();
            foreach (var item in runs.Inputs.Where(i => !names.Contains(i.Field)))
                Problem(
                    item.Line,
                    $"the train {json["train"]} takes no '{item.Field}'; its input has {Names(names)}."
                );
            foreach (var name in names.Where(n => !input.ContainsKey(n)))
            {
                if (string.Equals(name, "owner", StringComparison.Ordinal))
                    input[name] = Owner;
                else if (allContext.Contains(name))
                    input[name] = name;
                else
                {
                    Problem(
                        runs.Line,
                        $"the train input '{name}' has no context field to come from: write 'Input: {name} from <field>'."
                    );
                    continue;
                }
                Map(P(P(at, "input"), name), runs.Line);
            }
        }
        if (input.Count > 0)
        {
            json["input"] = input;
            Map(P(at, "input"), runs.Inputs.FirstOrDefault()?.Line ?? runs.Line);
        }
    }

    private JsonArray? StoredSteps(
        JsonObject json,
        LxRuns runs,
        Dictionary<string, JsonObject> outputs,
        Dictionary<string, JsonObject> context
    )
    {
        // What every done outcome stores: Stores: and Sets: lines, in the order written.
        foreach (var store in runs.Stores.Where(s => !outputs.ContainsKey(s.Output)))
            Problem(
                store.Line,
                $"the train {json["train"]} returns no '{store.Output}'"
                    + (
                        runs.Returns is null && _trains is null
                            ? ": say what it returns, 'Returns: <field> is a <type>'."
                            : $"; it returns {Names(outputs.Keys)}."
                    )
            );
        var steps = new List<(int Line, int Order, LxSet Set)>();
        var order = 0;
        foreach (var store in runs.Stores.Where(s => outputs.ContainsKey(s.Output)))
            steps.Add(
                (
                    store.Line,
                    order++,
                    new LxSet(store.Context, new LxRef(store.Output, store.Line), store.Line)
                )
            );
        foreach (var set in runs.Sets)
            steps.Add((set.Line, order++, set));
        var reduce =
            steps.Count == 0
                ? null
                : Steps(
                    steps.OrderBy(s => s.Line).ThenBy(s => s.Order).Select(s => s.Set),
                    outputs,
                    context,
                    "the train's output"
                );
        return reduce;
    }

    private Dictionary<string, LxAssign> ExampleAssigns(
        LxRuns runs,
        Dictionary<string, JsonObject> outputs
    )
    {
        var example = new Dictionary<string, LxAssign>(StringComparer.Ordinal);
        foreach (var assign in runs.Example)
        {
            if (!outputs.ContainsKey(assign.Field))
                Problem(
                    assign.Line,
                    $"'{assign.Field}' is not one of what the train returns ({Names(outputs.Keys)})."
                );
            else
                Once(example, assign.Field, assign, assign.Line, a => a.Line, "the example of");
        }
        return example;
    }

    private JsonObject OutcomeJson(
        string o,
        LxOutcome outcome,
        LxRuns runs,
        Dictionary<string, JsonObject> outputs,
        JsonArray? reduce,
        Dictionary<string, JsonObject> context
    )
    {
        var json1 = new JsonObject { ["outcome"] = outcome.Kind };
        if (outcome.When is { } when)
        {
            json1["when"] = Rule(when, "input", outputs, "what the train returns", context);
            Map(P(o, "when"), outcome.Line);
        }
        if (string.Equals(outcome.Kind, "done", StringComparison.Ordinal) && reduce is not null)
        {
            json1["reduce"] = new JsonObject { ["reduce"] = "set", ["steps"] = reduce.DeepClone() };
            Map(P(o, "reduce"), runs.Stores.FirstOrDefault()?.Line ?? runs.Sets[0].Line);
        }
        return json1;
    }

    private JsonObject ExampleValues(
        LxOutcome outcome,
        Dictionary<string, JsonObject> outputs,
        Dictionary<string, LxAssign> example
    )
    {
        var given = Equalities(outcome.When);
        var values = new JsonObject();
        foreach (var (name, shape) in outputs)
        {
            if (
                given.TryGetValue(name, out var value)
                || (example.TryGetValue(name, out var assign) && (value = assign.Value) is not null)
            )
                values[name] = Typed(value, shape, name);
            else
                Problem(
                    outcome.Line,
                    $"the example of '{outcome.Phrase}' has no value for '{name}': give it on an 'Example:' line."
                );
        }
        return values;
    }

    private void AddOutcomes(
        JsonObject json,
        string at,
        LxRuns runs,
        JsonObject outcomes,
        JsonObject examples
    )
    {
        if (runs.Outcomes.Count == 0)
            Problem(
                runs.Line,
                $"{runs.State} runs a train and says none of its outcomes: 'Outcome: \"<phrase>\" when …'."
            );
        json["outcomes"] = outcomes;
        Map(P(at, "outcomes"), runs.Outcomes.FirstOrDefault()?.Line ?? runs.Line);
        if (examples.Count > 0)
        {
            json["examples"] = examples;
            Map(P(at, "examples"), runs.Example.FirstOrDefault()?.Line ?? runs.Line);
        }
    }

    // The values a done outcome's rule pins: each 'field is value' it joins with 'and', or its one atom.
    private static Dictionary<string, LxValue> Equalities(LxRule? when)
    {
        var given = new Dictionary<string, LxValue>(StringComparer.Ordinal);
        if (when is null || string.Equals(when.Connective, "or", StringComparison.Ordinal))
            return given;
        foreach (var atom in when.Atoms)
            if (atom.Source is null or "input")
            {
                if (string.Equals(atom.Kind, "equals", StringComparison.Ordinal))
                    given[atom.Field] = atom.Value.NotNull();
                else if (
                    string.Equals(atom.Kind, "compare", StringComparison.Ordinal)
                    && string.Equals(atom.Op, "eq", StringComparison.Ordinal)
                )
                    given[atom.Field] = atom.Value.NotNull();
            }
        return given;
    }

    // ---------------------------------------------------------------- decisions

    // An outcome's phrase is one step across the machine's invokes.
    private bool NewPhrase(Dictionary<string, int> phrases, string phrase, int line)
    {
        if (phrases.TryGetValue(phrase, out var other))
        {
            Problem(
                line,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"the outcome '{phrase}' is already defined at line {other}."
                )
            );
            return false;
        }
        phrases[phrase] = line;
        return true;
    }

    private Dictionary<string, JsonObject> StateShapes(
        string state,
        Dictionary<string, JsonObject> machine
    ) => _stateShapes.GetValueOrDefault($"{_machine}/{state}") ?? machine;

    private void AddDecisions(JsonObject root)
    {
        foreach (var decision in _doc.Decisions)
            Once(_decisions, decision.Id, decision, decision.Line, d => d.Line, "the decision");
        if (_decisions.Count == 0)
            return;
        var decisions = new JsonObject();
        foreach (var decision in _decisions.Values)
            if (Decision(decision) is { } json)
                decisions[decision.Id] = json;
        root["decisions"] = decisions;
        Map("/decisions", _doc.Decisions[0].Line);
    }

    // A decision, its answers filled in: a yes or no one has Yes and No whether or not lines describe them.
    private JsonObject? Decision(LxDecision d)
    {
        var at = P("/decisions", d.Id);
        Map(at, d.Line);
        var problems = _problems.Count;
        if (!Trax.StateMachine.Features.Names.MachineId.IsMatch(d.Id))
            Problem(
                d.Line,
                $"'{d.Id}' is not a decision's id: lowercase words joined by single hyphens."
            );
        if (d.About is null)
            Problem(
                d.Line,
                $"the decision '{d.Id}' says the one context field the decider judges: 'About: <field>'."
            );
        var options = Answers(d);
        if (d.Decider is { } key && !Trax.StateMachine.Features.Names.MachineId.IsMatch(key))
            Problem(
                d.DeciderLine,
                $"'{key}' is not a decider's key: lowercase words joined by single hyphens."
            );
        if (_problems.Count > problems)
            return null;

        MapDecision(at, d, options);
        return new Trax.StateMachine.Features.DeclaredDecision(
            d.Id,
            d.Question,
            d.Kind,
            d.About.NotNull(),
            options
                .Select(o => new Trax.StateMachine.Features.DeclaredOption(
                    o.Name,
                    o.Description,
                    o.AtLeast,
                    o.Costly
                ))
                .ToList(),
            d.AtLeast,
            d.RefusesLine != 0,
            d.Eval,
            d.Decider ?? Trax.StateMachine.Features.DeclaredDecision.DefaultDecider
        ).ToJson(named: false);
    }

    private void MapDecision(string at, LxDecision d, List<LxOption> options)
    {
        Map(P(at, "question"), d.Line);
        Map(P(at, "kind"), d.Line);
        Map(P(at, "about"), d.AboutLine);
        Map(P(at, "options"), d.Options.FirstOrDefault()?.Line ?? d.Line);
        for (var i = 0; i < options.Count; i++)
            Map(
                P(P(at, "options"), i.ToString(CultureInfo.InvariantCulture)),
                options[i].Line == 0 ? d.Line : options[i].Line
            );
        Map(P(at, "atLeast"), d.AtLeastLine);
        Map(P(at, "refusesToGuess"), d.RefusesLine);
        Map(P(at, "eval"), d.EvalLine);
        Map(P(at, "decider"), d.DeciderLine == 0 ? d.Line : d.DeciderLine);
    }

    private static LxOption Undescribed(string name) =>
        new(name, Description: null, AtLeast: null, Costly: false, Level: false, Line: 0);

    // The decision's answers in order, each checked against its kind.
    private List<LxOption> Answers(LxDecision d)
    {
        var score = string.Equals(d.Kind, DecisionKinds.Score, StringComparison.Ordinal);
        var yesNo = string.Equals(d.Kind, DecisionKinds.YesNo, StringComparison.Ordinal);
        var seen = new Dictionary<string, LxOption>(StringComparer.Ordinal);
        foreach (var option in d.Options)
        {
            if (option.Level != score)
            {
                Problem(
                    option.Line,
                    score
                        ? "a score's answers are its levels, lowest first: 'Level: <Name> \"<description>\"'."
                        : "a choice's answers, and a yes or no one's, are 'Option:' lines; 'Level:' is a score's."
                );
                continue;
            }
            if (!Once(seen, option.Name, option, option.Line, o => o.Line, "the answer"))
                continue;
            if (!Trax.StateMachine.Features.Names.Member.IsMatch(option.Name))
                Problem(
                    option.Line,
                    $"'{option.Name}' is not an answer's name: a capital, then letters and digits."
                );
            if (yesNo && option.Name is not ("Yes" or "No"))
                Problem(
                    option.Line,
                    $"'{option.Name}' is not an answer a yes or no decision gives: it gives Yes or No."
                );
            if (!yesNo && option.Description is null)
                Problem(
                    option.Line,
                    $"the answer '{option.Name}' says what it means, in quotes: the decider judges by that, not by the name."
                );
        }
        if (yesNo)
            return
            [
                seen.GetValueOrDefault("Yes") ?? Undescribed("Yes"),
                seen.GetValueOrDefault("No") ?? Undescribed("No"),
            ];
        // Counted by the lines written, so a line refused above is not reported twice.
        if (d.Options.Count < 2)
            Problem(
                d.Line,
                score
                    ? $"the score '{d.Id}' has at least two levels: 'Level: <Name> \"<description>\"'."
                    : $"the decision '{d.Id}' has at least two options: 'Option: <Name> \"<description>\"'."
            );
        if (d.Options.Count > Trax.StateMachine.Features.DeclaredDecision.MaxOptions)
            Problem(
                d.Line,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"the decision '{d.Id}' has more than {Trax.StateMachine.Features.DeclaredDecision.MaxOptions} answers."
                )
            );
        return seen.Values.ToList();
    }

    // A state that decides: the decision by name and where each answer goes. The train, its input and output, and the
    // rules on the answer follow from the decision and are filled in when the glossary is read.
    private JsonObject Decides(
        string at,
        LxDecides decides,
        Dictionary<string, JsonObject> shapes,
        Dictionary<string, int> phrases
    )
    {
        Map(at, decides.Line);
        Map(P(at, "decides"), decides.Line);
        var json = new JsonObject { ["decides"] = decides.Decision };
        var context = StateShapes(decides.State, shapes);
        _decisions.TryGetValue(decides.Decision, out var decision);
        if (decision is null)
            Problem(
                decides.Line,
                $"'{decides.Decision}' is not a decision: a 'Decision: {decides.Decision} \"<question>\"' line declares it."
            );
        else if (decision.About is { } about && !context.ContainsKey(about))
            Problem(
                decides.Line,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"the decision '{decision.Id}' judges '{about}' (line {decision.AboutLine}), which is not a context field of {decides.State} ({Names(context.Keys)})."
                )
            );
        var answers =
            decision is null ? null
            : string.Equals(decision.Kind, DecisionKinds.YesNo, StringComparison.Ordinal)
                ? new List<string> { "Yes", "No" }
            : decision.Options.Select(o => o.Name).ToList();

        var outcomes = new JsonObject();
        var own = new Dictionary<string, LxDecisionOutcome>(StringComparer.Ordinal);
        foreach (var outcome in decides.Outcomes)
        {
            if (!Once(own, outcome.Phrase, outcome, outcome.Line, o => o.Line, "the outcome"))
                continue;
            if (!NewPhrase(phrases, outcome.Phrase, outcome.Line))
                continue;
            outcomes[outcome.Phrase] = DecisionOutcomeJson(
                P(P(at, "outcomes"), outcome.Phrase),
                decides,
                outcome,
                answers,
                context
            );
        }
        if (decides.Outcomes.Count == 0)
            Problem(
                decides.Line,
                $"{decides.State} makes a decision and says none of its outcomes: 'Outcome: \"<phrase>\" when <Option>'."
            );
        json["outcomes"] = outcomes;
        Map(P(at, "outcomes"), decides.Outcomes.FirstOrDefault()?.Line ?? decides.Line);
        return json;
    }

    private JsonObject DecisionOutcomeJson(
        string o,
        LxDecides decides,
        LxDecisionOutcome outcome,
        List<string>? answers,
        Dictionary<string, JsonObject> context
    )
    {
        Map(o, outcome.Line);
        var json1 = new JsonObject { ["outcome"] = outcome.Kind };
        if (outcome.Answers.Count > 0)
        {
            foreach (
                var answer in outcome.Answers.Where(a =>
                    answers is not null && !answers.Contains(a, StringComparer.Ordinal)
                )
            )
                Problem(
                    outcome.Line,
                    $"'{answer}' is not an answer the decision '{decides.Decision}' gives ({Names(answers.NotNull())})."
                );
            json1["answers"] = Strings(outcome.Answers);
            Map(P(o, "answers"), outcome.Line);
        }
        if (outcome.When is { } when)
        {
            foreach (var atom in when.Atoms.Where(a => a.Source is "input"))
                Problem(
                    outcome.Line,
                    $"a decision's outcome reads the answer by its option and the context for the rest, so '{atom.Field}' is never read from 'input'."
                );
            json1["when"] = Rule(
                when,
                "context",
                context,
                $"the context fields of {decides.State}"
            );
            Map(P(o, "when"), outcome.Line);
        }
        return json1;
    }

    // ---------------------------------------------------------------- views

    private JsonObject View(LxView view)
    {
        var at = P("/views", view.Name);
        Map(at, view.Line);
        var json = new JsonObject();
        var reads = new JsonArray();
        if (view.Reads is null)
            Problem(view.Line, $"the view '{view.Name}' says what it reads: 'Reads: <machine>'.");
        foreach (var machine in view.Reads ?? [])
        {
            var read = new JsonObject { ["machine"] = machine };
            // A system machine at a fixed key is read at it; nothing else has a key to read.
            if (
                _machines.TryGetValue(machine, out var m)
                && m.SystemLine != 0
                && m.KeyedBy is null
                && m.OwnedBy is null
            )
                read["key"] = m.SystemAt ?? $"{m.Id}/main";
            Map(
                P(
                    P(at, "reads"),
                    reads.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                ),
                view.ReadsLine
            );
            reads.Add(read);
        }
        json["reads"] = reads;
        Map(P(at, "reads"), view.ReadsLine == 0 ? view.Line : view.ReadsLine);
        var fields = new JsonObject();
        var seen = new Dictionary<string, LxViewField>(StringComparer.Ordinal);
        foreach (var field in view.Fields)
        {
            if (!Once(seen, field.Name, field, field.Line, f => f.Line, "the field"))
                continue;
            var json1 = ViewFieldJson(at, field);
            fields[field.Name] = json1;
        }
        if (view.Fields.Count == 0)
            Problem(
                view.Line,
                $"the view '{view.Name}' shows at least one field: 'Field: <name> from <machine>'s <field>'."
            );
        json["fields"] = fields;
        Map(P(at, "fields"), view.Fields.FirstOrDefault()?.Line ?? view.Line);
        return json;
    }

    private JsonObject ViewFieldJson(string at, LxViewField field)
    {
        var f = P(P(at, "fields"), field.Name);
        Map(f, field.Line);
        Map(P(f, "from"), field.Line);
        var json1 = new JsonObject { ["from"] = $"{field.Machine}.{field.Source}" };
        if (field.Labels.Count > 0)
        {
            var labels = new JsonObject();
            var given = new Dictionary<string, LxLabel>(StringComparer.Ordinal);
            foreach (var label in field.Labels)
                if (Once(given, label.State, label, label.Line, l => l.Line, "the label of"))
                {
                    labels[label.State] = label.Label;
                    Map(P(P(f, "labels"), label.State), label.Line);
                }
            json1["labels"] = labels;
            Map(P(f, "labels"), field.Labels[0].Line);
        }
        return json1;
    }

    // ---------------------------------------------------------------- fields, rules and values

    /// <summary>A field in the IR's shape: name, its type's keys, nullable, constraints, and its clauses.</summary>
    private JsonObject Field(LxField field, string source)
    {
        var json = new JsonObject { ["name"] = field.Name };
        var shape = Shape(field.Type.NotNull(), field.Line);
        foreach (var (key, value) in shape)
            json[key] = value?.DeepClone();
        json["nullable"] = field.MayBeEmpty;
        json["constraints"] = field.Where is { } where
            ? new JsonArray(
                Rule(where, source, new(StringComparer.Ordinal) { [field.Name] = json }, what: null)
            )
            : new JsonArray();
        if (field.Minimum is { } minimum)
            json["minimum"] = Number(minimum);
        if (field.Maximum is { } maximum)
            json["maximum"] = Number(maximum);
        if (field.Enum is { } values)
        {
            if (
                !string.Equals(json["type"]?.GetValue<string>(), "string", StringComparison.Ordinal)
            )
                Problem(
                    field.Line,
                    $"'{field.Name}' is {Describe(shape)}, and only a string is one of a list of values."
                );
            json["enum"] = Strings(values);
        }
        return json;
    }

    // A type's keys, without the field's own (name, nullable, constraints).
    private JsonObject Shape(LxTypeRef type, int line)
    {
        switch (type.Kind)
        {
            case LxTypeRef.List:
            {
                var values = Shape(type.Element.NotNull(), line);
                values["nullable"] = false;
                return new JsonObject { ["type"] = "array", ["values"] = values };
            }
            case LxTypeRef.Map:
                return MapShape(type, line);
            case LxTypeRef.Simple:
                return type.Name switch
                {
                    "string" or "number" or "integer" or "boolean" or "object" or "array" =>
                        new JsonObject { ["type"] = type.Name },
                    _ => new JsonObject { ["type"] = "string", ["format"] = type.Name },
                };
        }
        var named = Named(type.Name);
        if (named is null)
        {
            Problem(
                line,
                $"'{type.Name}' is not a type: a string, a number, an integer, a boolean, a uuid, a date, … or a 'Type:' this lexicon names."
            );
            return new JsonObject { ["type"] = "string" };
        }
        if (named.Values is { } enumValues)
            return new JsonObject { ["type"] = "string", ["enum"] = Strings(enumValues) };
        // A record that holds itself, directly or through another, has no end to write.
        if (!_expanding.Add(named.Name))
        {
            Problem(
                line,
                $"'{named.Name}' contains itself, so it has no end: hold an id in its place."
            );
            return new JsonObject { ["type"] = "object" };
        }
        var record = RecordShape(named);
        _expanding.Remove(named.Name);
        return record;
    }

    // A record is written out in place wherever it is named, so types that each hold the next twice write a number
    // of fields that doubles with every type. The fields one outermost record writes are counted, and past the cap
    // the record is a problem at its own line rather than a glossary too large to hold.
    private JsonObject RecordShape(LxType named)
    {
        var outermost = _expanding.Count == 1;
        if (outermost)
        {
            _outermost = named;
            _fieldsWritten = 0;
        }
        var fields = new JsonArray();
        foreach (var field in named.Has)
        {
            if (++_fieldsWritten > MaxFieldsWritten)
            {
                var top = _outermost.NotNull();
                if (_tooLarge.Add(top.Name))
                    Problem(
                        top.Line,
                        $"'{top.Name}' writes more than {MaxFieldsWritten} fields when its types are written out in place: hold an id in place of a type it repeats."
                    );
                break;
            }
            fields.Add(Field(field, "input"));
        }
        return new JsonObject { ["type"] = "object", ["fields"] = fields };
    }

    // The most fields one record writes, every record it holds counted, before it is a problem.
    internal const int MaxFieldsWritten = 10_000;

    // The outermost record being written out, and the fields it has written so far.
    private LxType? _outermost;
    private int _fieldsWritten;

    // The records already reported as too large, each reported once however often it is named.
    private readonly HashSet<string> _tooLarge = new(StringComparer.Ordinal);

    private JsonObject MapShape(LxTypeRef type, int line)
    {
        var values = Shape(type.Element.NotNull(), line);
        values["nullable"] = false;
        var map = new JsonObject { ["type"] = "object", ["values"] = values };
        // A key that is any string has no shape to check, as the host writes a Dictionary<string, T>.
        var keys = Shape(type.Key.NotNull(), line);
        if (
            keys.Count > 1
            || !string.Equals(keys["type"]?.GetValue<string>(), "string", StringComparison.Ordinal)
        )
        {
            keys["nullable"] = false;
            map["keys"] = keys;
        }
        return map;
    }

    private readonly HashSet<string> _expanding = new(StringComparer.Ordinal);

    private LxType? Named(string name)
    {
        if (_types.TryGetValue(name, out var type))
            return type;
        if (
            name.EndsWith("es", StringComparison.Ordinal)
            && _types.TryGetValue(name[..^2], out type)
        )
            return type;
        if (name.EndsWith('s') && _types.TryGetValue(name[..^1], out type))
            return type;
        return null;
    }

    private static JsonValue Number(double number) =>
        double.IsInteger(number) && Math.Abs(number) < 9007199254740992d
            ? JsonValue.Create((long)number)
            : JsonValue.Create(number);

    /// <summary>
    /// A rule in the IR's shape. A field is read from <paramref name="source"/> unless the atom names its own
    /// (<c>input x</c>, <c>context x</c>); a value is checked against the field's shape when it is known.
    /// </summary>
    private JsonObject Rule(
        LxRule rule,
        string source,
        Dictionary<string, JsonObject> fields,
        string? what,
        Dictionary<string, JsonObject>? context = null
    )
    {
        var atoms = rule.Atoms.Select(a => Atom(a, source, fields, what, context)).ToList();
        if (atoms.Count == 1)
            return atoms[0];
        return new JsonObject
        {
            ["rule"] = string.Equals(rule.Connective, "or", StringComparison.Ordinal)
                ? "any"
                : "all",
            ["rules"] = new JsonArray(atoms.Cast<JsonNode?>().ToArray()),
        };
    }

    private static JsonObject AbsentOr(string source, string field, JsonObject rule) =>
        new()
        {
            ["rule"] = "any",
            ["rules"] = new JsonArray(
                new JsonObject
                {
                    ["rule"] = "absent",
                    ["source"] = source,
                    ["field"] = field,
                },
                rule
            ),
        };

    private JsonObject Atom(
        LxAtom atom,
        string source,
        Dictionary<string, JsonObject> fields,
        string? what,
        Dictionary<string, JsonObject>? context
    )
    {
        if (string.Equals(atom.Kind, "custom", StringComparison.Ordinal))
            return new JsonObject { ["rule"] = "custom", ["name"] = atom.Name };
        var from = atom.Source ?? source;
        // "is absent or ...": the field missing, or the comparison after it.
        if (atom.Inner is { } inner)
            return AbsentOr(from, atom.Field, Atom(inner, source, fields, what, context));
        var shape = AtomShape(atom, from, source, fields, what, context);
        var json = new JsonObject { ["source"] = from, ["field"] = atom.Field };
        switch (atom.Kind)
        {
            case "equals" when atom.Value is LxBool b:
                if (
                    shape is not null
                    && !string.Equals(
                        shape["type"]?.GetValue<string>(),
                        "boolean",
                        StringComparison.Ordinal
                    )
                )
                    Problem(
                        atom.Line,
                        $"'{atom.Field}' is {Describe(shape)}, so it is not true or false."
                    );
                return Leaf("boolEquals", json, ("value", JsonValue.Create(b.Value)));
            case "equals":
                var text = ((LxText)atom.Value.NotNull()).Text;
                if (
                    shape is not null
                    && !string.Equals(
                        shape["type"]?.GetValue<string>(),
                        "string",
                        StringComparison.Ordinal
                    )
                )
                    Problem(
                        atom.Line,
                        $"'{atom.Field}' is {Describe(shape)}, so its value is not quoted."
                    );
                // The IR has no string equality: 'is "hit"' is one of a single value.
                return Leaf("oneOf", json, ("values", Strings([text])));
            case "oneOf":
                return Leaf("oneOf", json, ("values", Strings(atom.Values.NotNull())));
            case "ofType" or "arrayOf":
                return Leaf(atom.Kind, json, ("type", JsonValue.Create(atom.Type)));
            case "compare" or "count" or "length":
                return Compared(atom, shape, json);
            case "age":
                return Aged(atom, shape, json);
            default:
                return Leaf(atom.Kind, json);
        }
    }

    // The shape of the field an atom reads, when it is known, reporting a field that is not there. A rule on what a
    // train returns may read the context too ('context item'), and the field must be there.
    private JsonObject? AtomShape(
        LxAtom atom,
        string from,
        string source,
        Dictionary<string, JsonObject> fields,
        string? what,
        Dictionary<string, JsonObject>? context
    )
    {
        if (string.Equals(from, source, StringComparison.Ordinal))
        {
            var own = fields.GetValueOrDefault(atom.Field);
            if (what is not null && own is null)
                Problem(atom.Line, $"'{atom.Field}' is not one of {what} ({Names(fields.Keys)}).");
            return own;
        }
        if (context is null || !string.Equals(from, "context", StringComparison.Ordinal))
            return null;
        var shape = context.GetValueOrDefault(atom.Field);
        if (shape is null)
            Problem(atom.Line, $"'{atom.Field}' is not a context field ({Names(context.Keys)}).");
        return shape;
    }

    // An age is measured from a date, which a string field holds.
    private JsonObject Aged(LxAtom atom, JsonObject? shape, JsonObject json)
    {
        if (
            shape is not null
            && !string.Equals(shape["type"]?.GetValue<string>(), "string", StringComparison.Ordinal)
        )
            Problem(
                atom.Line,
                $"'{atom.Field}' is {Describe(shape)}, so it holds no date to measure an age from."
            );
        return Leaf(
            "age",
            json,
            ("op", JsonValue.Create(atom.Op)),
            ("value", JsonValue.Create(((LxText)atom.Value.NotNull()).Text))
        );
    }

    private JsonObject Compared(LxAtom atom, JsonObject? shape, JsonObject json)
    {
        var bound = ((LxNumber)atom.Value.NotNull()).Number;
        if (
            !string.Equals(atom.Kind, "compare", StringComparison.Ordinal)
            && !double.IsInteger(bound)
        )
            Problem(atom.Line, "a count or a length is a whole number.");
        if (
            string.Equals(atom.Kind, "compare", StringComparison.Ordinal)
            && shape is not null
            && shape["type"]?.GetValue<string>() is not ("number" or "integer")
        )
            Problem(
                atom.Line,
                $"'{atom.Field}' is {Describe(shape)}, so it is not compared with a number."
            );
        return Leaf(atom.Kind, json, ("op", JsonValue.Create(atom.Op)), ("value", Number(bound)));
    }

    private static JsonObject Leaf(
        string kind,
        JsonObject body,
        params (string Key, JsonNode? Value)[] extra
    )
    {
        var json = new JsonObject { ["rule"] = kind };
        foreach (var (key, value) in body)
            json[key] = value?.DeepClone();
        foreach (var (key, value) in extra)
            json[key] = value;
        return json;
    }

    // field is value, …: each value typed by the field's shape.
    private JsonObject Assigned(
        IEnumerable<LxAssign> assigns,
        Dictionary<string, JsonObject> shapes,
        string what,
        int line
    )
    {
        var json = new JsonObject();
        foreach (var assign in assigns)
        {
            if (json.ContainsKey(assign.Field))
            {
                Problem(assign.Line, $"'{assign.Field}' is given twice.");
                continue;
            }
            if (!shapes.TryGetValue(assign.Field, out var shape))
            {
                Problem(assign.Line, $"'{assign.Field}' is not {what} ({Names(shapes.Keys)}).");
                continue;
            }
            json[assign.Field] = Typed(assign.Value, shape, assign.Field);
        }
        _ = line;
        return json;
    }

    /// <summary>
    /// A value as its field's type reads it: a quoted text for a string, a number for a number, a whole one for an
    /// integer, true or false, a list in brackets for a list, <c>nothing</c> only where the field may be empty. With
    /// no shape, the value as written.
    /// </summary>
    private JsonNode? Typed(LxValue value, JsonObject? shape, string field)
    {
        if (value is LxRef r)
        {
            if (_constants.TryGetValue(r.Name, out var constant))
                return Resolve(constant) is { } resolved ? Typed(resolved, shape, field) : null;
            Problem(r.Line, $"'{r.Name}' is not a constant; a text value is quoted.");
            return null;
        }
        if (shape is null)
            return Untyped(value);
        var type = shape["type"]?.GetValue<string>();
        switch (value)
        {
            case LxNull:
                if (shape["nullable"]?.GetValue<bool>() != true)
                    Problem(
                        value.Line,
                        $"'{field}' may not be empty, so its value is never nothing."
                    );
                return null;
            case LxText t when string.Equals(type, "string", StringComparison.Ordinal):
                return TypedText(t, shape, field);
            case LxNumber n when string.Equals(type, "integer", StringComparison.Ordinal):
                if (!double.IsInteger(n.Number))
                    Problem(
                        value.Line,
                        $"'{field}' is an integer, so its value is a whole number."
                    );
                return Number(n.Number);
            case LxNumber n when string.Equals(type, "number", StringComparison.Ordinal):
                return Number(n.Number);
            case LxBool b when string.Equals(type, "boolean", StringComparison.Ordinal):
                return JsonValue.Create(b.Value);
            case LxList list when string.Equals(type, "array", StringComparison.Ordinal):
                var items = new JsonArray();
                foreach (var item in list.Items)
                    items.Add(Typed(item, shape["values"] as JsonObject, field));
                return items;
        }
        if (string.Equals(type, "object", StringComparison.Ordinal))
        {
            Problem(
                value.Line,
                $"'{field}' is an object, and a lexicon writes no object values: give it with a custom reduction."
            );
            return null;
        }
        Problem(value.Line, $"'{field}' is {Describe(shape)}, so its value is {Expected(type)}.");
        return null;
    }

    private JsonValue? TypedText(LxText t, JsonObject shape, string field)
    {
        var declared = (shape["enum"] as JsonArray)
            ?.Select(a => a.NotNull().GetValue<string>())
            .FirstOrDefault(a => string.Equals(a, t.Text, StringComparison.OrdinalIgnoreCase));
        // Rules compare a value as written, so a value in another case than its declared one would never
        // match one.
        if (declared is not null && !string.Equals(declared, t.Text, StringComparison.Ordinal))
            Problem(
                t.Line,
                $"\"{t.Text}\" is \"{declared}\" in the values of '{field}'; write it as declared."
            );
        else if (
            shape["enum"] is JsonArray allowed
            && !allowed.Any(a =>
                string.Equals(a?.GetValue<string>(), t.Text, StringComparison.OrdinalIgnoreCase)
            )
        )
            Problem(t.Line, $"\"{t.Text}\" is not one of the values of '{field}'.");
        return JsonValue.Create(t.Text);
    }

    private static string Expected(string? type) =>
        type switch
        {
            "string" => "quoted",
            "integer" => "a whole number",
            "number" => "a number",
            "boolean" => "true or false",
            "array" => "a list in brackets",
            _ => "something else",
        };

    private JsonNode? Untyped(LxValue value) =>
        value switch
        {
            LxText t => JsonValue.Create(t.Text),
            LxNumber n => Number(n.Number),
            LxBool b => JsonValue.Create(b.Value),
            LxList l => new JsonArray(l.Items.Select(Untyped).ToArray()),
            _ => null,
        };
}
