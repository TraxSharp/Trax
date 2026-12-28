using System.Text.Json;
using System.Text.Json.Nodes;

namespace Trax.StateMachine;

/// <summary>
/// The context fields a state's invoked train takes, as <see cref="IInvokeInputBuilder{TState,TTrigger}.Takes{TContext}"/>
/// names them, and how the run's input is made from them: each field's JSON given to the input field of its name.
/// </summary>
internal sealed class InvokeTakes(Type input)
{
    // The web defaults (camelCase names, matched ignoring case) a machine's records are written with; a context
    // already checked against its schema holds no null a train's input record would refuse.
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = false,
        RespectRequiredConstructorParameters = false,
    };

    /// <summary>The train's input record.</summary>
    internal Type Input { get; } = input;

    /// <summary>The fields, by their JSON names, or null until <c>Takes</c> is called.</summary>
    internal IReadOnlyList<string>? Fields { get; set; }

    /// <summary>The run's input, from the context the state was entered with.</summary>
    internal object? Create(JsonObject context)
    {
        var fields =
            Fields
            ?? throw new InvalidOperationException(
                $"The train input {Input.Name} was asked for before Takes named its fields."
            );
        var json = new JsonObject();
        foreach (var field in fields)
            json[field] = context[field]?.DeepClone();
        return json.Deserialize(Input, Json);
    }

    /// <summary>
    /// The input and output types of the train <paramref name="train"/> names: those of the one
    /// <c>IServiceTrain&lt;TInput, TOutput&gt;</c> it is or derives.
    /// </summary>
    /// <exception cref="ArgumentException">It is or derives none, or more than one.</exception>
    internal static (Type Input, Type Output) TrainTypes(Type train)
    {
        var generic = typeof(Trax.Effect.Services.ServiceTrain.IServiceTrain<,>);
        var contracts = train
            .GetInterfaces()
            .Prepend(train)
            .Where(t => t.IsGenericType && t.GetGenericTypeDefinition() == generic)
            .Distinct()
            .ToList();
        if (contracts.Count != 1)
            throw new ArgumentException(
                $"Invokes<{train.Name}>() reads the train's input and output from the IServiceTrain<TInput, TOutput> "
                    + $"it derives, and {train.Name} derives {contracts.Count}. Name a train interface that derives "
                    + "exactly one, or use Invokes<TTrain, TInput, TOutput>(input).",
                nameof(train)
            );
        var arguments = contracts[0].GetGenericArguments();
        return (arguments[0], arguments[1]);
    }
}
