using System.Globalization;
using System.Text.Json.Nodes;

namespace Trax.StateMachine.Features;

/// <summary>
/// The server-only half of a set of machines derived from features (<c>conformance/host.schema.json</c>, version 1;
/// ADR <c>Trax.Docs/adr/0058</c>): each machine's owner, who may start, fire and read it, the train each invoking state
/// runs, the policies between machines, the views and the provenance. <see cref="Read"/> accepts exactly what the
/// schema accepts, then refuses a file whose names do not agree with each other. Whether they agree with the IRs is
/// checked where the two are paired, at registration. Every refusal is a <see cref="FormatException"/> naming the key.
/// </summary>
internal sealed record HostFile(
    IReadOnlyDictionary<string, HostMachine> Machines,
    IReadOnlyList<HostPolicy> Policies,
    IReadOnlyDictionary<string, HostView> Views,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyList<Provenance>>> Provenance
)
{
    /// <summary>The only version this reader reads.</summary>
    internal const int Version = 1;

    private const string Document = "host.json";

    /// <summary>Reads a host file from its JSON text.</summary>
    /// <exception cref="FormatException">The text is not a host file this reader accepts; the message names the key.</exception>
    internal static HostFile Read(string json)
    {
        var at = new At(Document, "");
        var root = At.Parse(json, Document);
        at.Closed(root, "version", "machines", "policies", "views", "provenance");
        if (at["version"].Number(at.Required(root, "version")) != Version)
            throw at["version"].Fail($"must be {Version}.");

        var machines = ReadMachines(at, root);
        var policies = ReadPolicies(at, root);
        var views = ReadViews(at, root);
        var provenance = ReadProvenance(at, root);

        var file = new HostFile(machines, policies, views, provenance);
        file.Check(at);
        return file;
    }

    private static Dictionary<string, HostMachine> ReadMachines(At at, JsonObject root)
    {
        var machinesAt = at["machines"];
        var machines = new Dictionary<string, HostMachine>(StringComparer.Ordinal);
        var given = machinesAt.Object(at.Required(root, "machines"));
        if (given.Count == 0)
            throw machinesAt.Fail("must hold at least 1.");
        foreach (var (id, node) in given)
        {
            Names.MachineIdAt(machinesAt[id], JsonValue.Create(id));
            machines[id] = ReadMachine(machinesAt[id], id, machinesAt[id].Object(node));
        }
        return machines;
    }

    private static List<HostPolicy> ReadPolicies(At at, JsonObject root)
    {
        var policies = new List<HostPolicy>();
        if (root.ContainsKey("policies"))
        {
            var list = at["policies"].Array(root["policies"]);
            for (var i = 0; i < list.Count; i++)
                policies.Add(ReadPolicy(at["policies"][i], list[i]));
        }
        return policies;
    }

    private static Dictionary<string, HostView> ReadViews(At at, JsonObject root)
    {
        var views = new Dictionary<string, HostView>(StringComparer.Ordinal);
        if (root.ContainsKey("views"))
            foreach (var (name, node) in at["views"].Object(root["views"]))
            {
                var v = at["views"][name];
                v.Text(JsonValue.Create(name), 1, 200);
                var view = v.Object(node);
                v.Closed(view, "reads", "fields", "readers");
                var (reads, fields) = Features.Views.Read(v, view);
                views[name] = new HostView(
                    name,
                    reads,
                    fields,
                    ReadRule(v["readers"], v.Required(view, "readers"))
                );
            }
        return views;
    }

    private static Dictionary<
        string,
        IReadOnlyDictionary<string, IReadOnlyList<Provenance>>
    > ReadProvenance(At at, JsonObject root)
    {
        var provenance = new Dictionary<
            string,
            IReadOnlyDictionary<string, IReadOnlyList<Provenance>>
        >(StringComparer.Ordinal);
        if (root.ContainsKey("provenance"))
            foreach (var (machine, node) in at["provenance"].Object(root["provenance"]))
            {
                var m = at["provenance"][machine];
                Names.MachineIdAt(m, JsonValue.Create(machine));
                var parts = new Dictionary<string, IReadOnlyList<Provenance>>(
                    StringComparer.Ordinal
                );
                foreach (var (part, scenarios) in m.Object(node))
                {
                    m[part].Text(JsonValue.Create(part), 1, 400);
                    var list = m[part].Array(scenarios, minItems: 1);
                    parts[part] = list.Select((s, i) => ReadScenario(m[part][i], s)).ToList();
                }
                provenance[machine] = parts;
            }
        return provenance;
    }

    private static HostMachine ReadMachine(At at, string id, JsonObject machine)
    {
        at.Closed(
            machine,
            "schemaHash",
            "owner",
            "start",
            "read",
            "readBy",
            "movedBy",
            "triggers",
            "invokes",
            "ends",
            "effects",
            "handlers",
            "migrations"
        );
        var hash = at["schemaHash"].Text(at.Required(machine, "schemaHash"), 1, 128);

        var (systemKey, keyedBy) = ReadOwner(at, machine);

        var start = machine.ContainsKey("start") ? ReadRule(at["start"], machine["start"]) : null;
        var read = machine.ContainsKey("read") ? ReadRule(at["read"], machine["read"]) : null;
        var (readBy, movedBy) = ReadGrants(at, machine);

        var triggers = ReadTriggers(at, machine);
        var invokes = ReadInvokes(at, machine);

        var effects = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (machine.ContainsKey("effects"))
            foreach (var (trigger, type) in at["effects"].Object(machine["effects"]))
            {
                Names.MemberAt(at["effects"][trigger], JsonValue.Create(trigger));
                effects[trigger] = Names.TrainAt(at["effects"][trigger], type);
            }

        var (rules, reductions, lookups, parameters) = ReadHandlers(at, machine);

        var migrations = new SortedDictionary<int, string>();
        if (machine.ContainsKey("migrations"))
            foreach (var (from, type) in at["migrations"].Object(machine["migrations"]))
                migrations[MigrationVersionAt(at["migrations"][from], from)] = Names.TrainAt(
                    at["migrations"][from],
                    type
                );

        return new HostMachine(id, hash, systemKey, start, read, triggers, invokes)
        {
            Effects = effects,
            Rules = rules,
            Reductions = reductions,
            Lookups = lookups,
            LookupParameters = parameters,
            Ends = ReadEnds(at, machine),
            Migrations = migrations,
            KeyedBy = keyedBy,
            ReadBy = readBy,
            MovedBy = movedBy,
        };
    }

    // The owner: "user", or { "system": key }, the key fixed or { "keyedBy": [...] }.
    private static (string? SystemKey, IReadOnlyList<string>? KeyedBy) ReadOwner(
        At at,
        JsonObject machine
    )
    {
        string? systemKey = null;
        IReadOnlyList<string>? keyedBy = null;
        var owner = at.Required(machine, "owner");
        if (
            owner is JsonValue value
            && value.GetValueKind() == System.Text.Json.JsonValueKind.String
        )
        {
            if (!string.Equals(value.GetValue<string>(), "user", StringComparison.Ordinal))
                throw at["owner"].Fail("must be \"user\" or { \"system\": key }.");
        }
        else
        {
            var o = at["owner"].Object(owner);
            at["owner"].Closed(o, "system");
            var system = at["owner"].Required(o, "system");
            if (system is JsonObject keyed)
                keyedBy = Glossary.KeyedBy(at["owner"]["system"], keyed);
            else
                systemKey = Names.SystemKeyAt(at["owner"]["system"], system);
        }
        return (systemKey, keyedBy);
    }

    private static Dictionary<string, TriggerAccess> ReadTriggers(At at, JsonObject machine)
    {
        var triggers = new Dictionary<string, TriggerAccess>(StringComparer.Ordinal);
        if (machine.ContainsKey("triggers"))
            foreach (var (name, node) in at["triggers"].Object(machine["triggers"]))
            {
                var t = at["triggers"][name];
                Names.MemberAt(t, JsonValue.Create(name));
                var rule = t.Object(node);
                if (rule.ContainsKey("server"))
                {
                    t.Closed(rule, "server");
                    t["server"].True(rule["server"]);
                    triggers[name] = TriggerAccess.Server;
                }
                else
                    triggers[name] = new TriggerAccess(ReadRule(t, rule));
            }
        return triggers;
    }

    private static Dictionary<string, HostInvoke> ReadInvokes(At at, JsonObject machine)
    {
        var invokes = new Dictionary<string, HostInvoke>(StringComparer.Ordinal);
        if (machine.ContainsKey("invokes"))
            foreach (var (state, node) in at["invokes"].Object(machine["invokes"]))
            {
                var v = at["invokes"][state];
                Names.MemberAt(v, JsonValue.Create(state));
                var invoke = v.Object(node);
                if (invoke.ContainsKey("spawns"))
                {
                    invokes[state] = ReadSpawn(v, state, invoke);
                    continue;
                }
                v.Closed(invoke, "train", "input", "decision");
                var input = new Dictionary<string, string>(StringComparer.Ordinal);
                if (invoke.ContainsKey("input"))
                    foreach (var (field, from) in v["input"].Object(invoke["input"]))
                    {
                        Names.FieldNameAt(v["input"][field], JsonValue.Create(field));
                        input[field] = Names.FieldNameAt(v["input"][field], from);
                    }
                var train = Names.TrainAt(v["train"], v.Required(invoke, "train"));
                var decision = invoke.ContainsKey("decision")
                    ? DeclaredDecision.Read(
                        v["decision"],
                        v["decision"].Object(invoke["decision"]),
                        name: null
                    )
                    : null;
                CheckDecision(v, train, input, decision);
                invokes[state] = new HostInvoke(state, train, input) { Decision = decision };
            }
        return invokes;
    }

    // A state that spawns a machine: the child's id, and the context field its id goes into.
    private static HostInvoke ReadSpawn(At at, string state, JsonObject invoke)
    {
        at.Closed(invoke, "spawns", "childId");
        return new HostInvoke(
            state,
            Train: "",
            new Dictionary<string, string>(StringComparer.Ordinal)
        )
        {
            Spawns = Names.MachineIdAt(at["spawns"], invoke["spawns"]),
            ChildId = Names.FieldNameAt(at["childId"], at.Required(invoke, "childId")),
        };
    }

    // The states a spawned machine ends in, each done or failed.
    private static SortedDictionary<string, string> ReadEnds(At at, JsonObject machine)
    {
        var ends = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (machine.ContainsKey("ends"))
            foreach (var (state, kind) in at["ends"].Object(machine["ends"]))
            {
                Names.MemberAt(at["ends"][state], JsonValue.Create(state));
                ends[state] = at["ends"][state].OneOf(kind, "done", "failed");
            }
        return ends;
    }

    // The library train that asks a decision runs with one, given only the judged field; any other train has none.
    private static void CheckDecision(
        At v,
        string train,
        Dictionary<string, string> input,
        DeclaredDecision? decision
    )
    {
        var asks = string.Equals(train, DeclaredDecision.Train, StringComparison.Ordinal);
        if (decision is null)
        {
            if (asks)
                throw v["train"]
                    .Fail("is the train that asks a decision, and no 'decision' is given.");
            return;
        }
        if (!asks)
            throw v["decision"]
                .Fail($"is asked only by {DeclaredDecision.Train}, and the train is {train}.");
        if (
            input.Count != 1
            || !input.TryGetValue(DeclaredDecision.AboutInput, out var about)
            || !string.Equals(about, decision.About, StringComparison.Ordinal)
        )
            throw v["input"]
                .Fail(
                    $"must be {{ \"{DeclaredDecision.AboutInput}\": \"{decision.About}\" }}: the decider is given the judged field and nothing else."
                );
    }

    private static (
        SortedDictionary<string, string> Rules,
        SortedDictionary<string, string> Reductions,
        SortedDictionary<string, string> Lookups,
        SortedDictionary<string, IReadOnlyList<string>> Parameters
    ) ReadHandlers(At at, JsonObject machine)
    {
        var rules = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var reductions = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var lookups = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var parameters = new SortedDictionary<string, IReadOnlyList<string>>(
            StringComparer.Ordinal
        );
        if (machine.ContainsKey("handlers"))
        {
            var h = at["handlers"];
            var handlers = h.Object(machine["handlers"]);
            h.Closed(handlers, "rules", "reductions", "lookups");
            foreach (
                var (kind, into) in new[]
                {
                    ("rules", rules),
                    ("reductions", reductions),
                    ("lookups", lookups),
                }
            )
                if (handlers.ContainsKey(kind))
                    foreach (var (name, type) in h[kind].Object(handlers[kind]))
                    {
                        h[kind][name].Text(JsonValue.Create(name), 1, 200);
                        // A lookup run as a delegate names the context fields it is given instead of a class.
                        if (into == lookups && type is JsonObject delegated)
                            parameters[name] = LookupFieldsAt(h[kind][name], delegated);
                        else
                            into[name] = Names.TrainAt(h[kind][name], type);
                    }
        }
        return (rules, reductions, lookups, parameters);
    }

    private static List<string> LookupFieldsAt(At at, JsonObject lookup)
    {
        at.Closed(lookup, "from");
        var fields = at["from"].Distinct(at.Required(lookup, "from"), minItems: 1, Names.WordAt);
        return fields.Count <= Glossary.MaxLookupFields
            ? fields
            : throw at["from"].Fail("names more fields than a lookup is given.");
    }

    /// <summary>The version a migration steps from, as a key: a whole number from 1, with no sign or leading zero.</summary>
    internal static int MigrationVersionAt(At at, string from) =>
        from.Length is > 0 and <= 10
        && from[0] is >= '1' and <= '9'
        && from.All(char.IsAsciiDigit)
        && int.TryParse(from, System.Globalization.CultureInfo.InvariantCulture, out var version)
            ? version
            : throw at.Fail(
                "is not a version a migration steps from: a whole number from 1, with no leading zero."
            );

    // Who reads every owner's instances, and which triggers roles fire on them: each a reader, so a move across owners
    // never answers with what its caller may not read.
    private static (AccessRule? ReadBy, Dictionary<string, AccessRule> MovedBy) ReadGrants(
        At at,
        JsonObject machine
    )
    {
        var readBy = machine.ContainsKey("readBy")
            ? ReadReaders(at["readBy"], machine["readBy"])
            : null;
        var movedBy = new Dictionary<string, AccessRule>(StringComparer.Ordinal);
        if (!machine.ContainsKey("movedBy"))
            return (readBy, movedBy);
        var readers = readBy?.RoleSets[0] ?? [];
        foreach (var (trigger, node) in at["movedBy"].Object(machine["movedBy"]))
        {
            var t = at["movedBy"][trigger];
            Names.MemberAt(t, JsonValue.Create(trigger));
            var rule = ReadReaders(t, node);
            foreach (var role in rule.RoleSets[0])
                if (!readers.Contains(role, StringComparer.Ordinal))
                    throw t.Fail(
                        $"names the role '{role}', which 'readBy' does not: a mover reads too."
                    );
            movedBy[trigger] = rule;
        }
        return (readBy, movedBy);
    }

    // The roles whose callers read every owner's instances: one set, any of whose roles grants the read. Anyone signed
    // in is refused, and two sets would each have to be met, which no derivation writes.
    private static AccessRule ReadReaders(At at, JsonNode? node)
    {
        var readBy = ReadRule(at, node);
        if (readBy.IsAnyAuthenticated)
            throw at.Fail("names roles: anyone signed in would read every owner's instances.");
        if (readBy.RoleSets.Count != 1)
            throw at["roles"]
                .Fail("is one list of roles, any of which reads every owner's instances.");
        return readBy;
    }

    /// <summary>A client rule: role sets, each to be met by one of its roles, or any signed-in caller.</summary>
    private static AccessRule ReadRule(At at, JsonNode? node)
    {
        var rule = at.Object(node);
        var roles = rule.ContainsKey("roles");
        var any = rule.ContainsKey("anyAuthenticated");
        if (roles == any)
            throw at.Fail("must be { \"roles\": [[...]] } or { \"anyAuthenticated\": true }.");
        if (any)
        {
            at.Closed(rule, "anyAuthenticated");
            at["anyAuthenticated"].True(rule["anyAuthenticated"]);
            return AccessRule.AnyAuthenticated;
        }
        at.Closed(rule, "roles");
        var sets = at["roles"].Array(rule["roles"], minItems: 1);
        var read = new List<IReadOnlyList<string>>(sets.Count);
        for (var i = 0; i < sets.Count; i++)
            read.Add(at["roles"][i].Distinct(sets[i], 1, (a, n) => a.Text(n, 1, 128)));
        return new AccessRule(read);
    }

    private static HostPolicy ReadPolicy(At at, JsonNode? node)
    {
        var policy = at.Object(node);
        at.Closed(policy, "shape", "when", "then");
        var shape = at["shape"]
            .OneOf(at.Required(policy, "shape"), "linked", "broadcast", "toSystem");

        var w = at["when"];
        var when = w.Object(at.Required(policy, "when"));
        w.Closed(when, "machine", "enters");
        var source = Names.MachineIdAt(w["machine"], w.Required(when, "machine"));
        var enters = Names.MemberAt(w["enters"], w.Required(when, "enters"));

        var t = at["then"];
        var then = t.Object(at.Required(policy, "then"));
        var by = shape switch
        {
            "linked" => "link",
            "broadcast" => "inState",
            _ => "key",
        };
        t.Closed(then, "machine", by, "trigger");
        var target = Names.MachineIdAt(t["machine"], t.Required(then, "machine"));
        var trigger = Names.MemberAt(t["trigger"], t.Required(then, "trigger"));
        var how = shape switch
        {
            "linked" => Names.FieldNameAt(t["link"], t.Required(then, "link")),
            "broadcast" => Names.MemberAt(t["inState"], t.Required(then, "inState")),
            _ => Names.SystemKeyAt(t["key"], t.Required(then, "key")),
        };
        return new HostPolicy(shape, source, enters, target, trigger, how);
    }

    private static Provenance ReadScenario(At at, JsonNode? node)
    {
        var scenario = at.Object(node);
        at.Closed(scenario, "file", "line", "scenario");
        var line = at["line"].Integer(at.Required(scenario, "line"));
        if (line < 1)
            throw at["line"].Fail("must be 1 or more.");
        return new Provenance(
            at["file"].Text(at.Required(scenario, "file"), 1, 400),
            (long)line,
            at["scenario"].Text(at.Required(scenario, "scenario"), 0, 400)
        );
    }

    // The checks that need more than one key at a time.
    private void Check(At at)
    {
        foreach (var machine in Machines.Values)
        {
            var m = at["machines"][machine.Id];
            CheckMovedBy(m, machine);
            if (!machine.IsSystem)
                continue;
            CheckSystemMachine(m, machine);
        }

        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < Policies.Count; i++)
        {
            var policy = Policies[i];
            var p = at["policies"][i];
            // Two policies that wait for the same entry and fire the same trigger are one fire, named once.
            if (!seen.TryAdd(policy.Id, i))
                throw p.Fail(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"'{policy.Id}' is the policy at /policies/{seen[policy.Id]} again."
                    )
                );
            CheckPolicy(p, policy);
        }

        var systemKeys = Machines.ToDictionary(
            m => m.Key,
            m => m.Value.SystemKey,
            StringComparer.Ordinal
        );
        Features.Views.CheckNames(at["views"], Views.Values.Select(v => (v.Name, v.Reads)));
        foreach (var view in Views.Values)
            Features.Views.Check(
                at["views"][view.Name],
                view.Reads,
                view.Fields,
                systemKeys,
                Machines
                    .Values.Where(m => m.KeyedBy is not null)
                    .Select(m => m.Id)
                    .ToHashSet(StringComparer.Ordinal)
            );

        foreach (var machine in Provenance.Keys)
            if (!Machines.ContainsKey(machine))
                throw at["provenance"][machine].Fail($"'{machine}' is not a machine here.");
    }

    // A trigger moved across owners is one a client fires, never the server's alone or an effect's: its own rule still
    // has to admit the mover.
    private static void CheckMovedBy(At m, HostMachine machine)
    {
        foreach (var trigger in machine.MovedBy.Keys)
        {
            if (!machine.Triggers.TryGetValue(trigger, out var access) || access.IsServer)
                throw m["movedBy"]
                    [trigger]
                    .Fail(
                        "is moved across owners, so it is a trigger a client fires: give it a client rule."
                    );
            if (machine.Effects.ContainsKey(trigger))
                throw m["movedBy"]
                    [trigger]
                    .Fail("runs an effect, which its owner sends; it is not moved across owners.");
        }
    }

    private static void CheckSystemMachine(At m, HostMachine machine)
    {
        // A person sends an effect's trigger, and no person sends a system machine anything.
        if (machine.Effects.Count > 0)
            throw m["effects"].Fail("a system machine runs no effect: a person sends one.");
        if (
            machine.SystemKey is { } key
            && !key.StartsWith(machine.Id + "/", StringComparison.Ordinal)
        )
            throw m["owner"]["system"].Fail($"must start with the machine's id, '{machine.Id}/'.");
        // No client starts, reads or fires a system machine: the host starts it, views read it, the server
        // moves it.
        if (machine.Start is not null)
            throw m["start"].Fail("a system machine is started by the host, never by a client.");
        if (machine.Read is not null)
            throw m["read"].Fail("a system machine is read through a view, never directly.");
        if (machine.ReadBy is not null)
            throw m["readBy"].Fail("a system machine is read through a view, never directly.");
        if (machine.MovedBy.Count > 0)
            throw m["movedBy"].Fail("a system machine is moved by the server alone.");
        foreach (var (name, access) in machine.Triggers)
            if (!access.IsServer)
                throw m["triggers"]
                    [name]
                    .Fail("a system machine's triggers are fired by the server only.");
        foreach (var invoke in machine.Invokes.Values)
        foreach (var (field, from) in invoke.Input)
            if (string.Equals(from, HostInvoke.Owner, StringComparison.Ordinal))
                throw m["invokes"]
                    [invoke.State]["input"][field]
                    .Fail($"a system machine has no owner, so nothing is {HostInvoke.Owner}.");
    }

    private void CheckPolicy(At p, HostPolicy policy)
    {
        if (!Machines.TryGetValue(policy.When, out var source))
            throw p["when"]["machine"].Fail($"'{policy.When}' is not a machine here.");
        if (!Machines.TryGetValue(policy.Target, out var target))
            throw p["then"]["machine"].Fail($"'{policy.Target}' is not a machine here.");
        // A trigger a policy fires is the server's alone, never also a client's.
        if (!target.Triggers.TryGetValue(policy.Trigger, out var access))
            throw p["then"]
                ["trigger"]
                .Fail($"'{policy.Trigger}' is not a trigger '{target.Id}' serves.");
        if (!access.IsServer)
            throw p["then"]
                ["trigger"]
                .Fail(
                    $"'{policy.Trigger}' is a client's trigger; a policy fires a server-only one."
                );
        // A keyed system machine has an instance per key, moved by host code; no policy picks one.
        if (source.KeyedBy is not null)
            throw p["when"]
                ["machine"]
                .Fail($"'{source.Id}' is a keyed system machine, which sets off no policy.");
        if (target.KeyedBy is not null)
            throw p["then"]
                ["machine"]
                .Fail($"'{target.Id}' is a keyed system machine, which no policy moves.");
        CheckPolicyShape(p, policy, source, target);
    }

    private static void CheckPolicyShape(
        At p,
        HostPolicy policy,
        HostMachine source,
        HostMachine target
    )
    {
        switch (policy.Shape)
        {
            case "toSystem":
                if (target.SystemKey is null)
                    throw p["then"]
                        ["machine"]
                        .Fail($"'{target.Id}' is a user's machine; toSystem acts on a system one.");
                if (!string.Equals(policy.By, target.SystemKey, StringComparison.Ordinal))
                    throw p["then"]["key"].Fail($"'{target.Id}' is at '{target.SystemKey}'.");
                break;
            case "broadcast":
                if (source.SystemKey is null)
                    throw p["when"]["machine"].Fail("a broadcast starts from a system machine.");
                if (target.SystemKey is not null)
                    throw p["then"]["machine"].Fail("a broadcast reaches users' machines.");
                break;
            case "linked":
                if (source.SystemKey is not null)
                    throw p["when"]
                        ["machine"]
                        .Fail("a linked policy goes from one user's machine to another.");
                if (target.SystemKey is not null)
                    throw p["then"]
                        ["machine"]
                        .Fail("a linked policy goes from one user's machine to another.");
                break;
        }
    }
}
