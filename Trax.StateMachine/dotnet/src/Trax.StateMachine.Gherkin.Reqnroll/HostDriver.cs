using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Trax.Core.Extensions;
using Trax.Effect.Data.Services.DataContext;
using Trax.Effect.Enums;
using Trax.StateMachine.Features;
using Trax.StateMachine.Persistence;
using Trax.StateMachine.Persistence.FromIr;

namespace Trax.StateMachine.Gherkin.Reqnroll;

/// <summary>
/// A host in the test process, answering a scenario as it answers its clients (ADR <c>Trax.Docs/adr/0058</c>). A
/// person's start, triggers and view reads go over GraphQL with that person's own credential, so a trigger the host does
/// not serve them is not served and a rule that does not admit them is <c>FORBIDDEN</c>, as the host says it. A Given
/// is written through the host's store and sets off nothing; a step no person takes fires as the host's server does.
/// Time passing is waited for exactly, at most <see cref="MaxPass"/> a step, then the host is given
/// <see cref="TraxFeatureDriverOptions.Slack"/> to fire what fell due and run the policies it set off. A decision its
/// instance is asked waits for the When that names its outcome (<see cref="FeatureDecider"/>); disposing the driver
/// ends the scenario, and an asking still waiting then gets no answer.
/// </summary>
internal sealed class HostDriver(
    TraxFeatureDriverOptions options,
    Glossary glossary,
    string scenarioId,
    string feature = "",
    string? scenario = null
) : IScenarioDriver, IDisposable
{
    // Time passing on a host, and the slack that bounds its lag, are real time, as the host runs in it, so they are
    // waited out on the real clock.
    private static TimeProvider RealTime => TimeProvider.System;

    // What is due is due on the host's clock: the one its container registered.
    private TimeProvider HostClock => options.Host.GetRequiredService<TimeProvider>();

    private readonly HostFile _host = options.Host.GetRequiredService<HostFile>();

    public DateTimeOffset Now => HostClock.GetUtcNow();

    // A host runs its own lookups, which a scenario cannot set; a guard on one reads what the host looks up.
    public Facts FactsOf(InstanceKey key) => new(Now);

    /// <summary>The scenario the arrangers are given, set once the run that owns this driver has made it.</summary>
    internal FeatureScenario? Scenario { get; set; }

    // The host's lookup stays the host's: a Given on one hands its value to the test project's arranger, which seeds
    // what that lookup reads.
    public async ValueTask Look(InstanceKey key, string name, JsonNode? value)
    {
        if (!options.Arrangers.TryGetValue(name, out var arrange))
            throw new InvalidOperationException(
                $"The lookup '{name}' is the host's own, and a scenario run against a host cannot set it. Register "
                    + $"an arranger with TraxFeatureDriverOptions.Arrange(\"{name}\", ...) that seeds what the "
                    + "host's lookup reads, or run this scenario in memory."
            );
        var id = await IdOf(key).ConfigureAwait(false);
        var context = (await Read(key).ConfigureAwait(false))?.Context ?? [];
        await arrange(
                Scenario.NotNull(),
                new FeatureLookup(name, key.Machine, key.Owner, id, context, value?.DeepClone())
            )
            .ConfigureAwait(false);
    }

    private readonly Dictionary<InstanceKey, Guid> _ids = [];

    // A credential is made for a person as one actor: a person named again as another actor gets another.
    private readonly Dictionary<(string Person, string Actor), FeatureCredential> _credentials = [];
    private readonly Dictionary<string, GlossaryActor> _actors = new(StringComparer.Ordinal);

    // The newest history row when the current When began: what any instance entered after it is the When's cascade.
    private long _when;

    // Every instance the scenario named, read by the decider on another thread.
    private readonly ConcurrentDictionary<Guid, byte> _instances = new();
    private bool _joined;

    // A decision asked of an instance before its When said the outcome waits here; an answer the When gave before the
    // asking came waits for it. Both under the lock: the decider asks on the host's thread, the When on the scenario's.
    private readonly Lock _asks = new();
    private readonly Dictionary<Guid, TaskCompletionSource<Trax.Core.Decisions.Answer?>> _waiting =
    [];
    private readonly Dictionary<Guid, Trax.Core.Decisions.Answer?> _given = [];
    private bool _ended;

    // How many times each instance's decision was answered in this scenario.
    private readonly Dictionary<(Guid Instance, string Decision), int> _occurrences = [];

    private readonly ScriptedFeatureAnswers _scripted = new(glossary);

    private IReadOnlyDictionary<string, IMachineInternals> Machines =>
        options
            .Host.GetServices<IMachine>()
            .OfType<IMachineInternals>()
            .GroupBy(m => ((IMachine)m).Name, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

    public void Introduce(Person person) => _actors[person.Name] = person.Actor;

    public async ValueTask<Answer> Start(Person person, string machine)
    {
        _actors[person.Name] = person.Actor;
        var requestId = RequestId();
        var answer = await Send(
                person,
                new Operation(
                    machine,
                    "start",
                    $"mutation {{ machines {{ {FieldOf(machine)} {{ start(requestId: \"{requestId}\") {{ id state problem {{ code message }} }} }} }} }}",
                    new JsonObject { ["requestId"] = requestId }
                ),
                ["machines", FieldOf(machine), "start"]
            )
            .ConfigureAwait(false);
        // A refused start answers a problem and no id.
        if (answer is { Answer: Answer.Moved, Result: { } result })
            Remember(
                new InstanceKey(machine, person.Name),
                Guid.Parse(result["id"].NotNull().GetValue<string>())
            );
        return answer.Answer;
    }

    public async ValueTask Seed(InstanceKey key, string state, JsonObject? context)
    {
        var id = await IdOf(key).ConfigureAwait(false);
        var scope = options.Host.CreateAsyncScope();
        await using var scopeDisposal = scope.ConfigureAwait(false);
        var data = scope.ServiceProvider.GetRequiredService<IDataContext>();
        var row =
            await ServerFire
                .RowOf(data, key.Machine, id, CancellationToken.None)
                .ConfigureAwait(false)
            ?? throw new InvalidOperationException($"{Describe(key)} has no row to arrange.");
        var seeded = await ServerFire
            .Seed(
                scope.ServiceProvider,
                data,
                Machines,
                row,
                state,
                context,
                CancellationToken.None
            )
            .ConfigureAwait(false);
        var why = seeded switch
        {
            ServerFire.Fired.Failed failed => failed.Why,
            ServerFire.Fired.Busy busy => busy.Why,
            _ => null,
        };
        if (why is not null)
            throw new InvalidOperationException(
                $"{Describe(key)} could not be put in {state}: {why}."
            );
    }

    public async ValueTask BeginWhen()
    {
        var scope = options.Host.CreateAsyncScope();
        await using var scopeDisposal = scope.ConfigureAwait(false);
        var data = scope.ServiceProvider.GetRequiredService<IDataContext>();
        _when =
            await data.SnapshotTransitions.MaxAsync(t => (long?)t.Id).ConfigureAwait(false) ?? 0;
    }

    public async ValueTask<IReadOnlyList<string>> Cascaded(InstanceKey key)
    {
        if (!_ids.ContainsKey(key) && (key.Owner is not null || key.Key is not null))
            return [];
        return EnteredAfter(
            await History(key, await IdOf(key).ConfigureAwait(false)).ConfigureAwait(false),
            _when
        );
    }

    public async ValueTask<(string State, JsonObject Context)?> Read(InstanceKey key)
    {
        if (!_ids.ContainsKey(key) && (key.Owner is not null || key.Key is not null))
            return null;
        var id = await IdOf(key).ConfigureAwait(false);
        var scope = options.Host.CreateAsyncScope();
        await using var scopeDisposal = scope.ConfigureAwait(false);
        var data = scope.ServiceProvider.GetRequiredService<IDataContext>();
        var row = await data
            .SnapshotDrafts.AsNoTracking()
            .Where(d => d.Machine == key.Machine && d.Id == id)
            .Select(d => new { d.State, d.Context })
            .FirstOrDefaultAsync()
            .ConfigureAwait(false);
        return row is null ? null : (row.State, JsonNode.Parse(row.Context)?.AsObject() ?? []);
    }

    public async ValueTask<Answer> Fire(
        Person? person,
        InstanceKey key,
        string trigger,
        JsonObject? input
    )
    {
        if (person is null)
            return await FireAsServer(key, trigger, input).ConfigureAwait(false);
        _actors[person.Name] = person.Actor;
        if (key.Owner is not null && !_ids.ContainsKey(key))
            return new Answer.Refused(RefusalCode.NotFound, "No draft with that id.");
        var id = await IdOf(key).ConfigureAwait(false);
        var field = FieldOf(key.Machine);
        var operation = char.ToLowerInvariant(trigger[0]) + trigger[1..];
        var inputArgument = input is null ? "" : $"input: {Literal(input)}, ";
        var requestId = RequestId();
        var variables = new JsonObject { ["id"] = id.ToString(), ["requestId"] = requestId };
        if (input is not null)
            variables["input"] = input.DeepClone();
        var answer = await Send(
                person,
                new Operation(
                    key.Machine,
                    operation,
                    $"mutation {{ machines {{ {field} {{ {operation}(id: \"{id}\", {inputArgument}requestId: \"{requestId}\") {{ state problem {{ code message }} }} }} }} }}",
                    variables
                ),
                ["machines", field, operation]
            )
            .ConfigureAwait(false);
        await Settle().ConfigureAwait(false);
        return answer.Answer;
    }

    public async ValueTask<Answer> Outcome(
        InstanceKey key,
        string state,
        string phrase,
        string kind,
        JsonNode? output
    )
    {
        // The host's own train runs and says how it ended: the first move out of the state after the instance last entered
        // it, from its history, so a state it passed through on the way, or the move out of an earlier visit to the same
        // state, is not mistaken for where this outcome took it.
        var id = await IdOf(key).ConfigureAwait(false);
        var entered = Entered(await History(key, id).ConfigureAwait(false), state);
        // A state that decides is answered now, as the When says: its asking has been waiting for it.
        if (
            glossary.Machines[key.Machine].Invokes.TryGetValue(state, out var invoke)
            && invoke.Decision is { } decision
        )
            await GiveAnswer(key, id, decision, phrase, kind, output).ConfigureAwait(false);
        var deadline = RealTime.GetUtcNow() + options.Slack;
        while (true)
        {
            if (LeftBy(await History(key, id).ConfigureAwait(false), state, entered) is { } left)
            {
                // The host may have applied the outcome before this When began: its move and what it set off are
                // still this When's cascade.
                _when = Math.Min(_when, left.Id - 1);
                await Settle().ConfigureAwait(false);
                return new Answer.Moved(left.To);
            }
            if (RealTime.GetUtcNow() > deadline)
                return new Answer.Refused(
                    RefusalCode.InternalError,
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"The train {state} invokes did not end within {options.Slack.TotalSeconds:0.#} seconds."
                    )
                );
            await Task.Delay(100).ConfigureAwait(false);
        }
    }

    // The answer the When's outcome takes, from the decision's source, given to the asking that waits for it or kept for
    // the one to come.
    private async Task GiveAnswer(
        InstanceKey key,
        Guid id,
        DeclaredDecision decision,
        string phrase,
        string kind,
        JsonNode? output
    )
    {
        if (string.Equals(kind, "cancelled", StringComparison.Ordinal))
            throw new InvalidOperationException(
                $"'{phrase}' is the called-off outcome of the decision '{decision.Name}'. A decision is called off "
                    + "only when the host cancels its run, which a scenario on a host cannot make it do: run this "
                    + "scenario in memory."
            );
        var context = (await Read(key).ConfigureAwait(false))?.Context;
        var occurrence = _occurrences[(id, decision.Name)] =
            _occurrences.GetValueOrDefault((id, decision.Name)) + 1;
        var asking = new FeatureAsking(
            decision.Name,
            feature,
            scenario ?? scenarioId,
            occurrence,
            AboutOf(context?[decision.About]),
            phrase,
            Failed: string.Equals(kind, "failed", StringComparison.Ordinal),
            Choice: output?[DeclaredDecision.Choice] is JsonValue choice
                ? choice.GetValue<string>()
                : null
        );
        var source = options.DecisionAnswers.GetValueOrDefault(decision.Name) ?? _scripted;
        var answer = await source.Answer(asking, CancellationToken.None).ConfigureAwait(false);
        lock (_asks)
        {
            if (_waiting.Remove(id, out var waiting))
                waiting.TrySetResult(answer);
            else
                _given[id] = answer;
        }
    }

    // The judged field's value as the server gives it to the decider: a string's text, anything else's JSON.
    private static string? AboutOf(JsonNode? value) =>
        value switch
        {
            null => null,
            JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>(),
            _ => value.ToJsonString(),
        };

    /// <summary>
    /// The instance of this scenario whose current run is the one <paramref name="token"/> names, or null when none of
    /// its instances waits on it.
    /// </summary>
    internal async Task<Guid?> Waiting(string token)
    {
        var ids = _instances.Keys.ToList();
        if (ids.Count == 0)
            return null;
        var scope = options.Host.CreateAsyncScope();
        await using var scopeDisposal = scope.ConfigureAwait(false);
        var data = scope.ServiceProvider.GetRequiredService<IDataContext>();
        return await data
            .SnapshotDrafts.AsNoTracking()
            .Where(d => d.InvokeToken == token && ids.Contains(d.Id))
            .Select(d => (Guid?)d.Id)
            .FirstOrDefaultAsync()
            .ConfigureAwait(false);
    }

    /// <summary>
    /// The answer to a decision <paramref name="instance"/> is asked: the one its When gave, when it came first, or the
    /// one its When gives. Null, no answer, once the scenario has ended.
    /// </summary>
    internal async Task<Trax.Core.Decisions.Answer?> Asked(
        Guid instance,
        CancellationToken cancellationToken
    )
    {
        TaskCompletionSource<Trax.Core.Decisions.Answer?> waiting;
        lock (_asks)
        {
            if (_given.Remove(instance, out var given))
                return given;
            if (_ended)
                return null;
            waiting = new TaskCompletionSource<Trax.Core.Decisions.Answer?>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            _waiting[instance] = waiting;
        }
        try
        {
            return await waiting.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The run was called off (its state was left): a later When answers the next asking, not this one.
            lock (_asks)
                if (_waiting.TryGetValue(instance, out var still) && still == waiting)
                    _waiting.Remove(instance);
            throw;
        }
    }

    // An instance the scenario names: the decider may find its askings from here on.
    private Guid Remember(InstanceKey key, Guid id)
    {
        _ids[key] = id;
        _instances[id] = 0;
        // Only a scenario whose machines decide has askings to answer.
        if (!_joined && glossary.Decisions.Count > 0)
        {
            _joined = true;
            FeatureDecider.Instance.Join(this);
        }
        return id;
    }

    /// <summary>Ends the scenario: an asking still waiting gets no answer, and none comes to it after.</summary>
    public void Dispose()
    {
        FeatureDecider.Instance.Leave(this);
        lock (_asks)
        {
            _ended = true;
            foreach (var waiting in _waiting.Values)
                waiting.TrySetResult(null);
            _waiting.Clear();
            _given.Clear();
        }
    }

    /// <summary>
    /// One row of an instance's transition history: its revision and the move it wrote, the row's identity, and whether
    /// it was an arranging (a start or a save) rather than a move.
    /// </summary>
    internal readonly record struct Move(
        long Revision,
        string? From,
        string To,
        long Id = 0,
        bool Arranged = false
    );

    /// <summary>
    /// The states entered by the moves written after row <paramref name="mark"/>, in order: what a When and the policies,
    /// timers and outcomes after it did. A Given's arranging is not a move.
    /// </summary>
    internal static IReadOnlyList<string> EnteredAfter(IReadOnlyList<Move> history, long mark) =>
        history
            .Where(m => m.Id > mark && !m.Arranged)
            .OrderBy(m => m.Revision)
            .Select(m => m.To)
            .ToList();

    /// <summary>The revision at which the instance last entered <paramref name="state"/>, or 0 if it never did.</summary>
    internal static long Entered(IReadOnlyList<Move> history, string state) =>
        history
            .Where(m => string.Equals(m.To, state, StringComparison.Ordinal))
            .Select(m => m.Revision)
            .DefaultIfEmpty(0)
            .Max();

    /// <summary>
    /// Where the instance went when it left <paramref name="state"/> after <paramref name="entered"/>, or null if it has
    /// not left it since.
    /// </summary>
    internal static string? Left(IReadOnlyList<Move> history, string state, long entered) =>
        LeftBy(history, state, entered)?.To;

    private static Move? LeftBy(IReadOnlyList<Move> history, string state, long entered) =>
        history
            .Where(m =>
                m.Revision > entered
                && string.Equals(m.From, state, StringComparison.Ordinal)
                && !string.Equals(m.To, state, StringComparison.Ordinal)
            )
            .OrderBy(m => m.Revision)
            .Cast<Move?>()
            .FirstOrDefault();

    private async Task<List<Move>> History(InstanceKey key, Guid id)
    {
        var scope = options.Host.CreateAsyncScope();
        await using var scopeDisposal = scope.ConfigureAwait(false);
        var data = scope.ServiceProvider.GetRequiredService<IDataContext>();
        var row = await ServerFire
            .RowOf(data, key.Machine, id, CancellationToken.None)
            .ConfigureAwait(false);
        return await data
            .SnapshotTransitions.AsNoTracking()
            .Where(t => t.DraftRowId == row)
            .Select(t => new Move(
                t.Revision,
                t.FromState,
                t.ToState,
                t.Id,
                t.Kind == SnapshotTransitionKind.Start || t.Kind == SnapshotTransitionKind.Save
            ))
            .ToListAsync()
            .ConfigureAwait(false);
    }

    /// <summary>
    /// The longest one step's time passing may be against a host: it is waited for in real time, so a scenario that
    /// says more is refused rather than left to block the test run.
    /// </summary>
    internal static readonly TimeSpan MaxPass = TimeSpan.FromMinutes(10);

    public async ValueTask Pass(TimeSpan time)
    {
        if (time > MaxPass)
            throw new InvalidOperationException(
                $"{time} cannot pass against a host: time passing is waited for in real time, and a step may wait at most {MaxPass}. Run this scenario in memory."
            );
        await Task.Delay(time, RealTime).ConfigureAwait(false);
        await Settle().ConfigureAwait(false);
    }

    public async ValueTask<(IReadOnlyList<string>? Values, Answer? Refused)> View(
        Person person,
        string view,
        string field
    )
    {
        _actors[person.Name] = person.Actor;
        if (!_host.Views.TryGetValue(view, out var served))
            return (null, new Answer.NotServed($"no view {view}"));
        var shown = served.Fields.First(f =>
            string.Equals(f.Name, field, StringComparison.Ordinal)
        );
        var viewField = ViewFieldOf(view);
        var machineField = FieldOf(shown.Machine);
        var answer = await Send(
                person,
                new Operation(
                    Machine: null,
                    viewField,
                    $"{{ views {{ {viewField} {{ {machineField} {{ {field} }} }} }} }}",
                    []
                ),
                ["views", viewField, machineField]
            )
            .ConfigureAwait(false);
        if (answer.Answer is not Answer.Moved)
            return (null, answer.Answer);
        var node = answer.Node;
        var values = node switch
        {
            JsonArray rows => rows.Select(r => Text(r?[field])).ToList(),
            JsonObject one => [Text(one[field])],
            _ => [],
        };
        return (values, null);
    }

    // Waits for the host to fire what is due and the policies it owes, within the slack.
    private async Task Settle()
    {
        var deadline = RealTime.GetUtcNow() + options.Slack;
        while (RealTime.GetUtcNow() < deadline)
        {
            var scope = options.Host.CreateAsyncScope();
            await using var scopeDisposal = scope.ConfigureAwait(false);
            var data = scope.ServiceProvider.GetRequiredService<IDataContext>();
            var now = HostClock.GetUtcNow();
            var ids = _ids.Values.ToList();
            var due = await data
                .SnapshotDrafts.AnyAsync(d =>
                    ids.Contains(d.Id) && d.DueAt != null && d.DueAt <= now
                )
                .ConfigureAwait(false);
            var owed =
                _host.Policies.Count > 0
                && await data.MachinePolicyFires.AnyAsync().ConfigureAwait(false);
            if (!due && !owed)
                return;
            await Task.Delay(100).ConfigureAwait(false);
        }
    }

    private async Task<Answer> FireAsServer(InstanceKey key, string trigger, JsonObject? input)
    {
        var id = await IdOf(key).ConfigureAwait(false);
        var scope = options.Host.CreateAsyncScope();
        await using var scopeDisposal = scope.ConfigureAwait(false);
        var data = scope.ServiceProvider.GetRequiredService<IDataContext>();
        var row = await ServerFire
            .RowOf(data, key.Machine, id, CancellationToken.None)
            .ConfigureAwait(false);
        if (row is null)
            return new Answer.Refused(RefusalCode.NotFound, "No draft with that id.");
        var fired = await ServerFire
            .Fire(
                scope.ServiceProvider,
                data,
                Machines,
                row.Value,
                trigger,
                input,
                TransitionNote.Command(DraftOwner.System, trigger),
                beforeFiring: null,
                CancellationToken.None
            )
            .ConfigureAwait(false);
        await Settle().ConfigureAwait(false);
        return fired switch
        {
            Persistence.FromIr.ServerFire.Fired.Moved moved => new Answer.Moved(moved.State),
            Persistence.FromIr.ServerFire.Fired.Refused refused => new Answer.Refused(
                refused.Code,
                refused.Message
            ),
            Persistence.FromIr.ServerFire.Fired.Failed failed =>
                throw new InvalidOperationException(
                    $"{trigger} could not be fired on {Describe(key)}: {failed.Why}."
                ),
            Persistence.FromIr.ServerFire.Fired.Busy busy => throw new InvalidOperationException(
                $"{trigger} could not be fired on {Describe(key)}: {busy.Why}."
            ),
            _ => throw new InvalidOperationException("unknown result"),
        };
    }

    // A user's instance by the id its start answered, started as its owner when a Given names it first; a system
    // instance at its key, which the host started.
    private async Task<Guid> IdOf(InstanceKey key)
    {
        if (_ids.TryGetValue(key, out var id))
            return id;
        if (key.Key is not null)
        {
            // A keyed system machine's instance is started by host code, as the host's own trains start one.
            var scope = options.Host.CreateAsyncScope();
            await using var scopeDisposal = scope.ConfigureAwait(false);
            var started = await scope
                .ServiceProvider.GetRequiredService<IMachineInstances>()
                .Start(key.Machine, MachineKey.Of([.. key.Parts]))
                .ConfigureAwait(false);
            return Remember(key, started.Id);
        }
        if (key.Owner is null)
        {
            var systemKey =
                _host.Machines[key.Machine].SystemKey
                ?? throw new InvalidOperationException($"{key.Machine} has no system key.");
            return Remember(key, SystemInstanceStarter.IdOf(key.Machine, systemKey));
        }
        var owner = new Person(key.Owner, Actor(key.Owner, key.Machine));
        if (await Start(owner, key.Machine).ConfigureAwait(false) is not Answer.Moved)
            throw new InvalidOperationException(
                $"{key.Owner} could not start their {key.Machine} to arrange it."
            );
        return _ids[key];
    }

    // The actor the scenario introduced the owner as. A machine one actor owns can only be theirs; one several actors own
    // is never guessed, since the actor decides the credential the instance is started and moved with.
    private GlossaryActor Actor(string person, string machine)
    {
        if (_actors.TryGetValue(person, out var actor))
            return actor;
        var ownedBy = glossary.Machines[machine].OwnedBy.NotNull();
        if (ownedBy.Count == 1)
            return glossary.Actors[ownedBy[0]];
        throw new InvalidOperationException(
            $"{person}'s {machine} cannot be arranged before the scenario says who {person} is: several actors own a {machine}."
        );
    }

    /// <summary>The id of an instance the scenario started, or null if it started none.</summary>
    internal Guid? InstanceOf(InstanceKey key) => _ids.TryGetValue(key, out var id) ? id : null;

    /// <summary>
    /// A person's credential as <paramref name="actor"/>, as their own steps send it: made once per scenario for each
    /// actor the person is.
    /// </summary>
    internal FeatureCredential CredentialOf(string person, GlossaryActor actor)
    {
        if (_credentials.TryGetValue((person, actor.Name), out var credential))
            return credential;
        return _credentials[(person, actor.Name)] = options.Credential(
            new FeatureActor(actor.Name, actor.Roles, actor.AnyAuthenticated),
            person,
            scenarioId
        );
    }

    private sealed record Sent(Answer Answer, JsonObject? Result, JsonNode? Node);

    /// <summary>
    /// One request: a machine's operation (<paramref name="Machine"/> set) or a view's read, as a hand-written document
    /// and as the variables its persisted document takes.
    /// </summary>
    private sealed record Operation(
        string? Machine,
        string Name,
        string Document,
        JsonObject Variables
    );

    // The codes a host answers a request with before it reaches a machine or a view: the request is not one it runs,
    // so no step may read them as the machine's answer (a denial, or a trigger not served).
    private static readonly HashSet<string> PostureCodes = new(StringComparer.Ordinal)
    {
        "PERSISTED_OPERATION_REQUIRED",
        "PERSISTED_OPERATION_ID_MISMATCH",
        "CLIENT_OUTDATED",
        "SERVER_OUTDATED",
        "HC0020",
    };

    // The persisted id the manifest lists for an operation, or null when it lists none. A machine whose IR the host
    // serves differently from the one the manifest was exported with is refused: its ids are another version's.
    private string? PersistedId(ClientManifest manifest, Operation operation)
    {
        if (operation.Machine is null)
            return manifest
                .Views.FirstOrDefault(v =>
                    string.Equals(v.Operation, operation.Name, StringComparison.Ordinal)
                )
                ?.Id;
        var machine = manifest.Machines.FirstOrDefault(m =>
            string.Equals(m.Id, operation.Machine, StringComparison.Ordinal)
        );
        if (machine is null)
            return null;
        if (
            Machines.TryGetValue(operation.Machine, out var served)
            && ((IMachine)served).SchemaHash is { } hash
            && !string.Equals(hash, machine.IrHash, StringComparison.Ordinal)
        )
            throw new InvalidOperationException(
                $"The client manifest was exported from another version of {operation.Machine} than the host serves: export it again."
            );
        return machine
            .Documents.FirstOrDefault(d =>
                string.Equals(d.Operation, operation.Name, StringComparison.Ordinal)
            )
            ?.Id;
    }

    // Sends the operation as the person, by its persisted id when a manifest is set and as its document when not; the
    // answer at path. A field the schema does not have for them is not served.
    private async Task<Sent> Send(Person person, Operation operation, string[] path)
    {
        JsonObject sent;
        if (options.Manifest is { } manifest)
        {
            if (PersistedId(manifest, operation) is not { } id)
                return new Sent(
                    new Answer.NotServed(
                        $"the client manifest has no document for {operation.Machine ?? "the view"} {operation.Name}"
                    ),
                    Result: null,
                    Node: null
                );
            sent = new JsonObject { ["id"] = id, ["variables"] = operation.Variables };
        }
        else
            sent = new JsonObject { ["query"] = operation.Document };
        using var request = new HttpRequestMessage(HttpMethod.Post, options.GraphQLPath)
        {
            Content = new StringContent(sent.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        foreach (var (name, value) in CredentialOf(person.Name, person.Actor).Headers)
            request.Headers.TryAddWithoutValidation(name, value);
        using var response = await options.Client.SendAsync(request).ConfigureAwait(false);
        var body =
            JsonNode
                .Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false))
                ?.AsObject()
            ?? [];
        return Answered(body, operation, path);
    }

    // What the host answered: a refusal, an operation it does not serve, or the state the answer at path is in. A
    // posture refusal is the host not running the operation at all, and throws.
    private Sent Answered(JsonObject body, Operation operation, string[] path)
    {
        if (body["errors"] is JsonArray { Count: > 0 } errors)
        {
            var error = errors[0].NotNull();
            var code = error["extensions"]?["code"]?.GetValue<string>();
            if (code is not null && PostureCodes.Contains(code))
                throw new InvalidOperationException(
                    $"The host did not run {operation.Machine ?? "the view"} {operation.Name}: {code}, {error["message"]?.GetValue<string>()}"
                        + (
                            options.Manifest is null
                                ? " Set TraxFeatureDriverOptions.Manifest to the host's client manifest, so each operation is sent by its persisted id."
                                : ""
                        )
                );
            if (body["data"] is null && code is not ("FORBIDDEN" or "UNAUTHENTICATED"))
                return new Sent(
                    new Answer.NotServed(error["message"]?.GetValue<string>() ?? "refused"),
                    Result: null,
                    Node: null
                );
            return new Sent(
                new Answer.Refused(
                    RefusalCodes.TryParse(code, out var parsed) ? parsed : RefusalCode.Forbidden,
                    error["message"]?.GetValue<string>() ?? ""
                ),
                Result: null,
                Node: null
            );
        }
        JsonNode? node = body["data"];
        foreach (var segment in path)
            node = node?[segment];
        if (node is JsonObject result && result["problem"] is JsonObject problem)
            return new Sent(
                new Answer.Refused(
                    RefusalCodes.TryParse(problem["code"]?.GetValue<string>(), out var parsed)
                        ? parsed
                        : RefusalCode.InternalError,
                    problem["message"]?.GetValue<string>() ?? ""
                ),
                result,
                node
            );
        var state = (node as JsonObject)?["state"]?.GetValue<string>() ?? "";
        return new Sent(new Answer.Moved(state), node as JsonObject, node);
    }

    private static string RequestId() => $"f-{Guid.NewGuid():N}";

    private static string Describe(InstanceKey key) =>
        key.Owner is not null ? $"{key.Owner}'s {key.Machine}"
        : key.Key is not null ? $"{key.Machine} {key.Said}"
        : key.Machine;

    // "v-order" is vOrder, as the machines root names it.
    private static string FieldOf(string machine)
    {
        var words = machine.Split('-');
        return words[0]
            + string.Concat(words.Skip(1).Select(w => char.ToUpperInvariant(w[0]) + w[1..]));
    }

    // "shop sign" is shopSign, as the views root names it.
    private static string ViewFieldOf(string view)
    {
        var pascal = string.Concat(
            view.Split(' ', '-', '_')
                .Where(w => w.Length > 0)
                .Select(w => char.ToUpperInvariant(w[0]) + w[1..])
        );
        return char.ToLowerInvariant(pascal[0]) + pascal[1..];
    }

    private static string Text(JsonNode? value) =>
        value switch
        {
            null => "",
            JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>(),
            _ => value.ToJsonString(),
        };

    // A JSON value as a GraphQL literal: an object's keys bare, every value as JSON writes it.
    private static string Literal(JsonNode? node) =>
        node switch
        {
            null => "null",
            JsonObject o => "{ "
                + string.Join(", ", o.Select(kv => $"{kv.Key}: {Literal(kv.Value)}"))
                + " }",
            JsonArray a => "[" + string.Join(", ", a.Select(Literal)) + "]",
            _ => node.ToJsonString(),
        };
}
