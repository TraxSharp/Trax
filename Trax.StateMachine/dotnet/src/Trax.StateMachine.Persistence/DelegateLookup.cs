using System.Globalization;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;

namespace Trax.StateMachine.Persistence;

/// <summary>
/// Runs a lookup registered as a delegate: parses the context fields it is given into its first parameters, fills the
/// rest from the owner, the token and the scope's services, and writes what it returns as the rule reads it.
/// </summary>
internal static class DelegateLookup
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    /// <summary>
    /// The lookup's value, or <see langword="false"/> for <c>Ran</c> when a field it is given is null or does not parse
    /// into its parameter: then it is not run, and every rule that reads it fails.
    /// </summary>
    internal static async ValueTask<(bool Ran, JsonNode? Value)> Run(
        string name,
        Delegate look,
        IReadOnlyList<string> from,
        JsonObject context,
        MachineLookupOwner owner,
        IServiceProvider services,
        CancellationToken cancellationToken
    )
    {
        var parameters = look.Method.GetParameters();
        if (parameters.Length < from.Count)
            throw new InvalidOperationException(
                $"The lookup '{name}' is given {from.Count} field(s) ({string.Join(", ", from)}), and its delegate "
                    + $"takes {parameters.Length} parameter(s). Its first parameters are the fields, in order."
            );
        var arguments = new object?[parameters.Length];
        for (var i = 0; i < from.Count; i++)
        {
            if (Parse(context[from[i]], parameters[i].ParameterType) is not { } value)
                return (false, null);
            arguments[i] = value;
        }
        for (var i = from.Count; i < parameters.Length; i++)
            arguments[i] = Service(parameters[i].ParameterType, owner, services, cancellationToken);
        var result = await Await(Invoke(look, arguments)).ConfigureAwait(false);
        return (true, Write(result));
    }

    // A field's value as the parameter's type, or null when it is null or does not parse.
    private static object? Parse(JsonNode? field, Type type)
    {
        if (field is null)
            return null;
        try
        {
            return field.Deserialize(type, Json);
        }
        catch (JsonException)
        {
            return null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static object Service(
        Type type,
        MachineLookupOwner owner,
        IServiceProvider services,
        CancellationToken cancellationToken
    ) =>
        type == typeof(CancellationToken) ? cancellationToken
        : type == typeof(MachineLookupOwner) ? owner
        : services.GetRequiredService(type);

    private static object? Invoke(Delegate look, object?[] arguments)
    {
        try
        {
            return look.DynamicInvoke(arguments);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
    }

    // What a delegate returns, awaited when it is a task: a Task, a Task of a value, or a ValueTask of one.
    private static async Task<object?> Await(object? returned)
    {
        if (returned is null)
            return null;
        if (returned is ValueTask done)
        {
            await done.ConfigureAwait(false);
            return null;
        }
        var type = returned.GetType();
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ValueTask<>))
            returned = type.GetMethod(nameof(ValueTask<int>.AsTask))
                ?.Invoke(returned, parameters: null);
        if (returned is not Task task)
            return returned;
        await task.ConfigureAwait(false);
        // A Task with no value is a Task<VoidTaskResult> underneath, whose result is not the lookup's.
        var taskType = task.GetType();
        return taskType.IsGenericType && taskType.GetGenericArguments()[0].IsPublic
            ? taskType.GetProperty(nameof(Task<int>.Result))?.GetValue(task)
            : null;
    }

    // An instant is written in UTC with a zone, the form an age rule reads; anything else as its JSON.
    private static JsonNode? Write(object? value) =>
        value switch
        {
            null => null,
            DateTimeOffset at => Instant(at.UtcDateTime),
            DateTime at => Instant(
                at.Kind == DateTimeKind.Local
                    ? at.ToUniversalTime()
                    : DateTime.SpecifyKind(at, DateTimeKind.Utc)
            ),
            _ => JsonSerializer.SerializeToNode(value, value.GetType(), Json),
        };

    private static JsonValue Instant(DateTime utc) =>
        JsonValue.Create(utc.ToString(format: "O", CultureInfo.InvariantCulture));
}
