using System.Collections;
using System.Reflection;
using HotChocolate.Language;

namespace Trax.Api.GraphQL.Contracts;

/// <summary>
/// Checks that a train's input and output fit a contract field by name, nullability and shape,
/// and collects every mismatch so startup names them all at once.
/// </summary>
/// <remarks>
/// An output fits when every field of the schema's type has a member of the same name on the CLR
/// type (camelCase, or its <c>[JsonPropertyName]</c>), whose value cannot be null where the field
/// is non-null, recursively. Members the schema does not name are never served. An input fits when
/// every argument or input field has a member and every member has an argument, so nothing the
/// caller sends is dropped and nothing the train reads is never sent.
/// </remarks>
internal sealed class ContractTypeFit(ContractDocument document)
{
    private readonly NullabilityInfoContext _nullability = new();
    private readonly HashSet<(string, Type, bool)> _seen = [];

    /// <summary>Every mismatch found so far, each naming where it is.</summary>
    public List<string> Problems { get; } = [];

    /// <summary>Checks a field's answer: <paramref name="type"/> against <paramref name="clr"/>.</summary>
    /// <param name="where">The schema coordinate, for the message.</param>
    /// <param name="type">The field's type in the schema.</param>
    /// <param name="clr">The CLR type that answers it.</param>
    /// <param name="nullability">The CLR value's nullability, when known.</param>
    public void Output(string where, ITypeNode type, Type clr, NullabilityInfo? nullability) =>
        Fit(where, type, clr, nullability, output: true);

    /// <summary>
    /// Checks a field's arguments against the members of the train's input
    /// <paramref name="clr"/>: each argument a member, each member an argument.
    /// </summary>
    public void Arguments(
        string where,
        IReadOnlyList<InputValueDefinitionNode> arguments,
        Type clr
    ) => Members(where, arguments, clr, "argument");

    /// <summary>Checks one input value against <paramref name="clr"/>.</summary>
    public void Input(string where, ITypeNode type, Type clr, NullabilityInfo? nullability) =>
        Fit(where, type, clr, nullability, output: false);

    private void Fit(
        string where,
        ITypeNode type,
        Type clr,
        NullabilityInfo? nullability,
        bool output
    )
    {
        var underlying = Nullable.GetUnderlyingType(clr);
        var clrNullable =
            underlying is not null || nullability?.ReadState == NullabilityState.Nullable;
        var valueType = underlying ?? clr;

        if (type is NonNullTypeNode nonNull)
        {
            if (output && clrNullable)
                Problems.Add(
                    $"{where} is non-null in the schema, but {Describe(clr)} can be null."
                );
            Shape(where, nonNull.Type, valueType, nullability, output);
            return;
        }

        if (!output && !clrNullable && nullability is not null)
            Problems.Add(
                $"{where} may be null in the schema, but {Describe(clr)} cannot hold null: make it nullable."
            );
        Shape(where, type, valueType, nullability, output);
    }

    private void Shape(
        string where,
        ITypeNode type,
        Type clr,
        NullabilityInfo? nullability,
        bool output
    )
    {
        switch (type)
        {
            case ListTypeNode list:
                if (ElementOf(clr) is not { } element)
                {
                    Problems.Add($"{where} is a list in the schema, but {Describe(clr)} is not.");
                    return;
                }
                Fit(where + "[]", list.Type, element, ElementNullability(nullability), output);
                return;
            case NamedTypeNode named:
                Named(where, named.Name.Value, clr, output);
                return;
            case NonNullTypeNode nonNull:
                Shape(where, nonNull.Type, clr, nullability, output);
                return;
        }
    }

    private void Named(string where, string typeName, Type clr, bool output)
    {
        if (ElementOf(clr) is not null)
        {
            Problems.Add(
                $"{where} is a single {typeName} in the schema, but {Describe(clr)} is a list."
            );
            return;
        }

        if (document.Enum(typeName) is { } enumType)
        {
            Enum(where, enumType, clr, output);
            return;
        }

        if (output && document.Object(typeName) is { } objectType)
        {
            Object(where, objectType, clr);
            return;
        }

        if (!output && document.InputObject(typeName) is { } inputType)
        {
            if (!_seen.Add((typeName, clr, output)))
                return;
            Members(typeName, inputType.Fields, clr, "input field");
            return;
        }

        if (output && document.InputObject(typeName) is not null)
        {
            Problems.Add($"{where} answers the input type {typeName}, which the schema cannot.");
            return;
        }

        if (!Scalar(typeName, clr))
            Problems.Add(
                document.Object(typeName) is not null || document.InputObject(typeName) is not null
                    ? $"{where} is {typeName} in the schema, but {Describe(clr)} does not fit it."
                    : $"{where} is {typeName} in the schema, which {Describe(clr)} does not fit "
                        + "(String and ID: string; ID also Guid, int, long; Int: int; Float: double, "
                        + "float, decimal; Boolean: bool)."
            );
    }

    private void Object(string where, ObjectTypeDefinitionNode objectType, Type clr)
    {
        var typeName = objectType.Name.Value;
        if (!_seen.Add((typeName, clr, true)))
            return;
        if (IsScalar(clr))
        {
            Problems.Add(
                $"{where} is the object {typeName} in the schema, but {Describe(clr)} is a scalar."
            );
            return;
        }
        foreach (var field in objectType.Fields)
        {
            var path = typeName + "." + field.Name.Value;
            if (field.Arguments.Count > 0)
            {
                Problems.Add(
                    $"{path} takes arguments; in a contract schema only a root field may (its train reads them)."
                );
                continue;
            }
            if (MemberNamed(clr, field.Name.Value) is not { } property)
            {
                Problems.Add(
                    $"{path} has no member on {Describe(clr)}: add a property '{field.Name.Value}' "
                        + "(or one with [JsonPropertyName(\""
                        + field.Name.Value
                        + "\")])."
                );
                continue;
            }
            Fit(
                path,
                field.Type,
                property.PropertyType,
                _nullability.Create(property),
                output: true
            );
        }
    }

    private void Members(
        string where,
        IReadOnlyList<InputValueDefinitionNode> values,
        Type clr,
        string what
    )
    {
        var members = Settable(clr).ToList();
        foreach (var value in values)
        {
            var path = where + "." + value.Name.Value;
            if (members.Find(p => Matches(p, value.Name.Value)) is not { } property)
            {
                Problems.Add(
                    $"The {what} {path} has no member on {Describe(clr)}, so what the caller sends would be dropped."
                );
                continue;
            }
            Fit(
                path,
                value.Type,
                property.PropertyType,
                _nullability.Create(property),
                output: false
            );
        }
        foreach (var member in members)
            if (!values.Any(v => Matches(member, v.Name.Value)))
                Problems.Add(
                    $"{Describe(clr)}.{member.Name} has no {what} on {where}, so it would never be sent."
                );
    }

    private void Enum(string where, EnumTypeDefinitionNode enumType, Type clr, bool output)
    {
        if (clr == typeof(string))
            return;
        if (!clr.IsEnum)
        {
            Problems.Add(
                $"{where} is the enum {enumType.Name.Value}, but {Describe(clr)} is not an enum."
            );
            return;
        }

        var schemaValues = enumType
            .Values.Select(v => v.Name.Value)
            .ToHashSet(StringComparer.Ordinal);
        var clrValues = System
            .Enum.GetNames(clr)
            .ToDictionary(ContractJson.EnumValueOf, n => n, StringComparer.Ordinal);
        if (output)
        {
            foreach (var (value, member) in clrValues)
                if (!schemaValues.Contains(value))
                    Problems.Add(
                        $"{Describe(clr)}.{member} is answered as {value}, which the enum {enumType.Name.Value} does not have."
                    );
        }
        else
        {
            foreach (var value in schemaValues)
                if (!clrValues.ContainsKey(value))
                    Problems.Add(
                        $"The enum value {enumType.Name.Value}.{value} has no member on {Describe(clr)}."
                    );
        }
    }

    private static bool Scalar(string typeName, Type clr) =>
        typeName switch
        {
            "String" => clr == typeof(string),
            "ID" => clr == typeof(string)
                || clr == typeof(Guid)
                || clr == typeof(int)
                || clr == typeof(long),
            "Int" => clr == typeof(int) || clr == typeof(short) || clr == typeof(byte),
            "Float" => clr == typeof(double) || clr == typeof(float) || clr == typeof(decimal),
            "Boolean" => clr == typeof(bool),
            _ => false,
        };

    private static bool IsScalar(Type clr) =>
        clr.IsPrimitive
        || clr.IsEnum
        || clr == typeof(string)
        || clr == typeof(decimal)
        || clr == typeof(Guid);

    private static Type? ElementOf(Type clr)
    {
        if (clr == typeof(string) || typeof(IDictionary).IsAssignableFrom(clr))
            return null;
        if (clr.IsArray)
            return clr.GetElementType();
        var enumerable =
            clr.IsGenericType && clr.GetGenericTypeDefinition() == typeof(IEnumerable<>)
                ? clr
                : clr.GetInterfaces()
                    .FirstOrDefault(i =>
                        i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>)
                    );
        return enumerable?.GetGenericArguments()[0];
    }

    private static NullabilityInfo? ElementNullability(NullabilityInfo? list) =>
        list switch
        {
            { ElementType: { } element } => element,
            { GenericTypeArguments: [var only] } => only,
            _ => null,
        };

    private static PropertyInfo? MemberNamed(Type clr, string name) =>
        clr.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .FirstOrDefault(p => p.GetIndexParameters().Length == 0 && Matches(p, name));

    private static IEnumerable<PropertyInfo> Settable(Type clr) =>
        clr.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.GetIndexParameters().Length == 0 && p.SetMethod is { IsPublic: true });

    private static bool Matches(PropertyInfo property, string name) =>
        string.Equals(ContractJson.NameOf(property), name, StringComparison.Ordinal);

    private static string Describe(Type clr) => clr.FullName ?? clr.Name;
}
