using System.Text.Json;
using System.Text.Json.Serialization;
using HotChocolate.Language;

namespace Trax.Api.GraphQL.Contracts;

/// <summary>
/// How a contract schema's values cross between GraphQL and a train: arguments become the train's
/// input through JSON, and the train's output becomes a JSON tree the schema's fields read by name.
/// Members are named in camelCase and enums in the schema's <c>UPPER_SNAKE</c> spelling, so
/// <c>PullRequest</c> is <c>PULL_REQUEST</c> both ways.
/// </summary>
internal static class ContractJson
{
    /// <summary>Reads arguments into a train's input: names in any case, enums by schema name.</summary>
    public static readonly JsonSerializerOptions Input = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper) },
    };

    /// <summary>Writes a train's output as the tree the schema's fields read.</summary>
    public static readonly JsonSerializerOptions Output = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        // Writing never refuses: the startup check already holds a member that may be null away
        // from a field that may not.
        RespectNullableAnnotations = false,
        RespectRequiredConstructorParameters = false,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper) },
    };

    /// <summary>The name a CLR member is read and written under.</summary>
    public static string NameOf(System.Reflection.PropertyInfo property) =>
        property.GetCustomAttributes(typeof(JsonPropertyNameAttribute), inherit: true)
            is [JsonPropertyNameAttribute named, ..]
            ? named.Name
            : JsonNamingPolicy.CamelCase.ConvertName(property.Name);

    /// <summary>The schema spelling of a CLR enum member.</summary>
    public static string EnumValueOf(string memberName) =>
        JsonNamingPolicy.SnakeCaseUpper.ConvertName(memberName);

    /// <summary>A train's output as a tree, whatever form the run handed it back in.</summary>
    public static JsonElement ToTree(object? output, Type outputType) =>
        output switch
        {
            null => JsonSerializer.SerializeToElement((object?)null, Output),
            JsonElement element => element,
            _ => JsonSerializer.SerializeToElement(output, outputType, Output),
        };

    /// <summary>
    /// The value a field of type <paramref name="type"/> answers from <paramref name="value"/>: a
    /// scalar or an enum as its CLR value, an object as the tree its own fields read, a list as a
    /// list of those, and null for a missing or null member.
    /// </summary>
    public static object? Read(JsonElement value, ITypeNode type, ContractDocument document)
    {
        if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;

        return type switch
        {
            NonNullTypeNode nonNull => Read(value, nonNull.Type, document),
            ListTypeNode list when value.ValueKind == JsonValueKind.Array => value
                .EnumerateArray()
                .Select(item => Read(item, list.Type, document))
                .ToList(),
            NamedTypeNode named => ReadNamed(value, named.Name.Value, document),
            _ => throw new InvalidOperationException(
                $"The answer has a {value.ValueKind} where the schema has {type}."
            ),
        };
    }

    private static object? ReadNamed(JsonElement value, string typeName, ContractDocument document)
    {
        if (document.IsObject(typeName))
            return value;
        if (document.IsEnum(typeName))
            return value.GetString();

        return typeName switch
        {
            "String" => value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : value.ToString(),
            "ID" => value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : value.GetRawText(),
            "Int" => value.GetInt32(),
            "Float" => value.GetDouble(),
            "Boolean" => value.GetBoolean(),
            _ => throw new InvalidOperationException(
                $"The contract schema has the scalar '{typeName}', which Trax does not serve."
            ),
        };
    }

    /// <summary>The member <paramref name="name"/> of an object tree, or null.</summary>
    public static JsonElement Member(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var member)
            ? member
            : default;

    /// <summary>
    /// The JSON of the arguments a resolver was given, as the train's input reads it: every
    /// argument by name, or the one <c>input</c> object alone when the field unwraps it.
    /// </summary>
    public static string ArgumentsJson(
        IReadOnlyDictionary<string, object?> arguments,
        string? unwrap
    ) =>
        unwrap is not null
            ? JsonSerializer.Serialize(arguments.GetValueOrDefault(unwrap), Input)
            : JsonSerializer.Serialize(arguments, Input);
}
