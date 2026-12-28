using System.Linq.Expressions;
using System.Text.Json.Nodes;

namespace Trax.StateMachine;

// The shorthand that writes less and builds the same machine: a context most states share, a train whose input is
// taken from the context by name, and differential samples read from the rules.
public sealed partial class MachineBuilder<TState, TTrigger>
{
    private (Type Type, ContextSchema Schema)? _defaultContext;
    private bool _samplesFromRules;
    private readonly Dictionary<string, IReadOnlyList<string>> _lookupParameters = new(
        StringComparer.Ordinal
    );

    /// <inheritdoc />
    public IMachineBuilder<TState, TTrigger> LookupFrom<TContext>(
        string name,
        params Expression<Func<TContext, object?>>[] from
    )
    {
        ArgumentNullException.ThrowIfNull(from);
        BindLookupFrom(name, [.. from.Select(MemberPath.Of)]);
        return this;
    }

    void IIrMachineBuilder<TState, TTrigger>.LookupFrom(string name, IReadOnlyList<string> from) =>
        BindLookupFrom(name, from);

    // A lookup the host runs as a delegate registered under its name, given these context fields.
    private void BindLookupFrom(string name, IReadOnlyList<string> from)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (from.Count == 0)
            throw new ArgumentException(
                $"The lookup '{name}' names the context fields it is given, at least one.",
                nameof(from)
            );
        _lookupParameters[name] = from;
        _lookups.Remove(name);
    }

    // Each field a delegate lookup is given is in the context of every state whose moves read the lookup, so the
    // value it is given is the one the state holds, not one a rename left behind.
    private void RefuseLookupFieldsOutsideTheirContexts()
    {
        var problems = new List<string>();
        foreach (var t in _declarativeTransitions)
        {
            if (!_contextSchemas.TryGetValue(t.From, out var schema))
                continue;
            var reads = t
                .Checks.Select(c => c.Rule)
                .Prepend(t.Guard)
                .SelectMany(Rules.LookupNames)
                .Distinct(StringComparer.Ordinal);
            foreach (var name in reads)
            foreach (var field in _lookupParameters.GetValueOrDefault(name) ?? [])
                if (!schema.Fields.Any(f => string.Equals(f.Name, field, StringComparison.Ordinal)))
                    problems.Add(
                        $"The lookup '{name}' is given '{field}', which the context of {t.From} "
                            + $"({_contextTypes.GetValueOrDefault(t.From)?.Name ?? "an empty context"}) "
                            + $"does not have, and {t.From} -{t.Trigger}-> {t.To} reads it."
                    );
        }
        if (problems.Count > 0)
            throw new InvalidOperationException(
                $"The machine '{_id}' cannot be built: "
                    + string.Join(' ', problems.Distinct(StringComparer.Ordinal))
            );
    }

    /// <inheritdoc />
    public IMachineBuilder<TState, TTrigger> Context<TContext>()
    {
        _defaultContext = (typeof(TContext), SchemaReflection.For<TContext>());
        return this;
    }

    // Every state that declares no context of its own, and is not validated by a delegate, takes the default one.
    private void ApplyDefaultContext()
    {
        if (_defaultContext is not { } context)
            return;
        foreach (var state in Enum.GetValues<TState>())
            if (!_contextSchemas.ContainsKey(state) && !_delegateValidators.Contains(state))
                ((IIrStateBuilder<TState, TTrigger>)In(state)).Context(
                    context.Type,
                    context.Schema
                );
    }

    private IInvokeInputBuilder<TState, TTrigger> InvokesTaking(
        Type train,
        TState state,
        IStateBuilder<TState, TTrigger> builder
    )
    {
        var (input, output) = InvokeTakes.TrainTypes(train);
        var takes = new InvokeTakes(input);
        var draft = new InvokeDraft(
            state,
            train,
            input,
            output,
            (context, _) => takes.Create(context)
        )
        {
            Takes = takes,
        };
        _invokes.Add(draft);
        return new TakesBuilder(new InvokeBuilder(this, builder, draft), takes);
    }

    private sealed class TakesBuilder(IInvokeBuilder<TState, TTrigger> invoke, InvokeTakes takes)
        : IInvokeInputBuilder<TState, TTrigger>
    {
        public IInvokeBuilder<TState, TTrigger> Takes<TContext>(
            params Expression<Func<TContext, object?>>[] fields
        )
        {
            ArgumentNullException.ThrowIfNull(fields);
            var names = fields.Select(MemberPath.Of).ToList();
            if (
                names
                    .GroupBy(n => n, StringComparer.Ordinal)
                    .FirstOrDefault(g => g.Skip(1).Any()) is
                { } twice
            )
                throw new ArgumentException(
                    $"Takes names '{twice.Key}' more than once; name each field once.",
                    nameof(fields)
                );
            takes.Fields = names;
            return invoke;
        }
    }

    // What an Invokes<TTrain>().Takes(...) names must be in the state's context and in the train's input, with the same
    // type, and every input field that may not be null must be named.
    private IEnumerable<string> TakesProblems(TState state, string train, InvokeTakes takes)
    {
        if (takes.Fields is not { } fields)
        {
            yield return $"the state {state} invokes {train} and never says what it takes. Add "
                + ".Takes((MyContext c) => c.Field, ...) after Invokes<"
                + train
                + ">().";
            yield break;
        }
        var declared = _contextTypes.GetValueOrDefault(state)?.Name ?? "an empty context";
        var context = _contextSchemas.GetValueOrDefault(state)?.Fields ?? [];
        var (input, error) = InputSchema(takes.Input);
        if (input is null)
        {
            yield return $"the state {state} invokes {train}, whose input {takes.Input.Name} has no schema: {error}";
            yield break;
        }
        foreach (var name in fields)
        {
            var from = context.FirstOrDefault(f =>
                string.Equals(f.Name, name, StringComparison.Ordinal)
            );
            var to = input.Fields.FirstOrDefault(f =>
                string.Equals(f.Name, name, StringComparison.Ordinal)
            );
            if (from is null)
                yield return $"the state {state} invokes {train} and takes '{name}', which is not a field of its "
                    + $"context ({declared}).";
            else if (to is null)
                yield return $"the state {state} invokes {train} and takes '{name}', which its input "
                    + $"{takes.Input.Name} does not have.";
            else if (from.Type != to.Type || (from.Nullable && !to.Nullable))
                yield return $"the state {state} invokes {train} and takes '{name}', a "
                    + $"{(from.Nullable ? "nullable " : "")}{from.Type} in its context and a "
                    + $"{(to.Nullable ? "nullable " : "")}{to.Type} in {takes.Input.Name}.";
        }
        foreach (
            var field in input.Fields.Where(f =>
                !f.Nullable && !fields.Contains(f.Name, StringComparer.Ordinal)
            )
        )
            yield return $"the state {state} invokes {train}, whose input {takes.Input.Name} needs "
                + $"'{field.Name}', and Takes does not name it.";
    }

    private static (ContextSchema? Schema, string? Error) InputSchema(Type input)
    {
        try
        {
            return (SchemaReflection.ForInput(input), null);
        }
        catch (InvalidOperationException ex)
        {
            return (null, ex.Message);
        }
    }

    // A set from the input reads a field the trigger's input record, or the train's output, has.
    private void RefuseSetsFromMissingFields(
        Dictionary<TTrigger, (Type Type, ContextSchema Schema)> declaredInputs,
        Dictionary<TState, InvokeDefinition<TState>> invokes
    )
    {
        var problems = new List<string>();
        foreach (var t in _declarativeTransitions)
            if (
                declaredInputs.TryGetValue(t.Trigger, out var input)
                && !_effects.Exists(e =>
                    EqualityComparer<TTrigger>.Default.Equals(e.Trigger, t.Trigger)
                )
            )
                problems.AddRange(
                    MissingFrom(t.Reduce, input.Schema)
                        .Select(f =>
                            $"the transition {t.From} -{t.Trigger}-> {t.To} sets '{f}' from its input, and "
                            + $"{input.Type.Name} has no field '{f}'."
                        )
                );
        foreach (var invoke in invokes.Values)
            problems.AddRange(
                invoke
                    .Done.SelectMany(e => MissingFrom(e.Reduce, invoke.OutputSchema))
                    .Select(f =>
                        $"the outcome of {invoke.State} sets a field from '{f}', and "
                        + $"{invoke.OutputType.Name} has no field '{f}'."
                    )
            );
        if (problems.Count > 0)
            throw new InvalidOperationException(
                $"The machine '{_id}' cannot be built: "
                    + string.Join(
                        ' ',
                        problems
                            .Distinct(StringComparer.Ordinal)
                            .Select(p => char.ToUpperInvariant(p[0]) + p[1..])
                    )
            );
    }

    private static IEnumerable<string> MissingFrom(Reduction? reduce, ContextSchema schema) =>
        reduce is Reduction.Set set
            ? set
                .Steps.Select(s => s.Source)
                .OfType<ValueSource.FromInput>()
                .Select(f => f.Field)
                .Where(f =>
                    !schema.Fields.Any(x => string.Equals(x.Name, f, StringComparison.Ordinal))
                )
            : [];

    // The samples each trigger's rules imply, after any written by hand, none twice.
    private void AddSamplesFromRules(
        Dictionary<TTrigger, (Type Type, ContextSchema Schema)> declaredInputs
    )
    {
        foreach (var trigger in _declarativeTransitions.Select(t => t.Trigger).Distinct())
        {
            if (!declaredInputs.TryGetValue(trigger, out var input))
                continue;
            var rules = _declarativeTransitions
                .Where(t => EqualityComparer<TTrigger>.Default.Equals(t.Trigger, trigger))
                .SelectMany(t => t.Checks.Select(c => c.Rule).Prepend(t.Guard))
                .OfType<Rule>();
            if (!_diffSamples.TryGetValue(trigger, out var list))
                _diffSamples[trigger] = list = [];
            foreach (var sample in BoundarySamples.For(input.Schema, rules))
                if (!list.Exists(s => JsonNode.DeepEquals(s, sample)))
                    list.Add(sample);
        }
    }
}
