using System.Text.Json.Nodes;
using Trax.StateMachine;
using Trax.StateMachine.Gherkin;
using RunAnswer = Trax.StateMachine.Gherkin.Answer;

namespace Trax.Cli.Machines.Decisions;

/// <summary>
/// The in-memory driver, noting the instance's state and context each time a When delivers an outcome, before it is
/// delivered: where a decision's outcome is named, that is what the decider would have judged.
/// </summary>
internal sealed class ExampleDriver(IScenarioDriver inner) : IScenarioDriver
{
    /// <summary>Each outcome delivered, in order: the instance, its state, the phrase and its context then.</summary>
    internal List<(
        InstanceKey Key,
        string State,
        string Phrase,
        JsonObject Context
    )> Told { get; } = [];

    public void Introduce(Person person) => inner.Introduce(person);

    public ValueTask<RunAnswer> Start(Person person, string machine) =>
        inner.Start(person, machine);

    public ValueTask Seed(InstanceKey key, string state, JsonObject? context) =>
        inner.Seed(key, state, context);

    public ValueTask<(string State, JsonObject Context)?> Read(InstanceKey key) => inner.Read(key);

    public ValueTask BeginWhen() => inner.BeginWhen();

    public ValueTask<IReadOnlyList<string>> Cascaded(InstanceKey key) => inner.Cascaded(key);

    public ValueTask<RunAnswer> Fire(
        Person? person,
        InstanceKey key,
        string trigger,
        JsonObject? input
    ) => inner.Fire(person, key, trigger, input);

    public async ValueTask<RunAnswer> Outcome(
        InstanceKey key,
        string state,
        string phrase,
        string kind,
        JsonNode? output
    )
    {
        var now = await inner.Read(key).ConfigureAwait(false);
        Told.Add((key, state, phrase, now?.Context.DeepClone().AsObject() ?? []));
        return await inner.Outcome(key, state, phrase, kind, output).ConfigureAwait(false);
    }

    public ValueTask Pass(TimeSpan time) => inner.Pass(time);

    public DateTimeOffset Now => inner.Now;

    public Facts FactsOf(InstanceKey key) => inner.FactsOf(key);

    public ValueTask Look(InstanceKey key, string name, JsonNode? value) =>
        inner.Look(key, name, value);

    public ValueTask<(IReadOnlyList<string>? Values, RunAnswer? Refused)> View(
        Person person,
        string view,
        string field
    ) => inner.View(person, view, field);
}
