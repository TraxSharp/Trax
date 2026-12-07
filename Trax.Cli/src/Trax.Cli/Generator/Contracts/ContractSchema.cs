using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GraphQLParser;
using GraphQLParser.AST;
using Trax.Cli.Models;

namespace Trax.Cli.Generator.Contracts;

/// <summary>
/// A contract schema file read for <c>trax generate --contract</c>: the file as written, its SHA-256, its types and
/// its root fields, checked against what <c>AddContractSchema</c> serves before anything is generated. Every problem
/// is named at once.
/// </summary>
internal sealed class ContractSchema
{
    private static readonly IReadOnlySet<string> Scalars = new HashSet<string>(
        ["String", "ID", "Int", "Float", "Boolean"],
        StringComparer.Ordinal
    );

    private readonly Dictionary<string, GraphQLObjectTypeDefinition> _objects = new(
        StringComparer.Ordinal
    );
    private readonly Dictionary<string, GraphQLInputObjectTypeDefinition> _inputs = new(
        StringComparer.Ordinal
    );
    private readonly Dictionary<string, GraphQLEnumTypeDefinition> _enums = new(
        StringComparer.Ordinal
    );
    private readonly List<string> _problems = [];

    private ContractSchema(string fileName, byte[] bytes)
    {
        FileName = fileName;
        Bytes = bytes;
        Sha256 = HashOf(bytes);
        var stem = Path.GetFileNameWithoutExtension(fileName);
        Name = NamingConventions.ToKebabCase(stem);
        Pascal = NamingConventions.ToPascalCase(stem);
    }

    /// <summary>The file's name, which the hub keeps it under (<c>contracts/&lt;FileName&gt;</c>).</summary>
    public string FileName { get; }

    /// <summary>The file, byte for byte.</summary>
    public byte[] Bytes { get; }

    /// <summary>The file's SHA-256, lower-case hex: what <c>--check</c> compares.</summary>
    public string Sha256 { get; }

    /// <summary>The schema's name in the host (<c>tracker</c>), served at <c>/&lt;Name&gt;/graphql</c>.</summary>
    public string Name { get; }

    /// <summary>The PascalCase name the registration is named after (<c>TrackerContract</c>).</summary>
    public string Pascal { get; }

    public string QueryType { get; private set; } = "Query";

    public string MutationType { get; private set; } = "Mutation";

    public string SubscriptionType { get; private set; } = "Subscription";

    /// <summary>Every object type but the roots, by name.</summary>
    public IEnumerable<GraphQLObjectTypeDefinition> Objects =>
        _objects.Values.Where(o => !IsRoot(o.Name.StringValue));

    public IEnumerable<GraphQLInputObjectTypeDefinition> Inputs => _inputs.Values;

    public IEnumerable<GraphQLEnumTypeDefinition> Enums => _enums.Values;

    /// <summary>Every root field, queries first, then mutations, then subscriptions, each in file order.</summary>
    public IReadOnlyList<ContractRootField> Fields { get; private set; } = [];

    /// <summary>The SHA-256 of <paramref name="bytes"/>, lower-case hex.</summary>
    public static string HashOf(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>Reads and checks the file at <paramref name="path"/>.</summary>
    /// <exception cref="InvalidOperationException">The file cannot be read, or cannot be served as a contract.</exception>
    public static async Task<ContractSchema> ReadAsync(string path)
    {
        byte[] bytes;
        try
        {
            bytes = await File.ReadAllBytesAsync(path).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException(
                $"Cannot read the contract schema {path}: {ex.Message}",
                ex
            );
        }
        return Read(Path.GetFileName(path), bytes);
    }

    /// <summary>Reads and checks a file's bytes, named <paramref name="fileName"/>.</summary>
    /// <exception cref="InvalidOperationException">The file cannot be served as a contract.</exception>
    public static ContractSchema Read(string fileName, byte[] bytes)
    {
        var schema = new ContractSchema(fileName, bytes);
        GraphQLDocument document;
        try
        {
            document = Parser.Parse(
                global::Trax.Cli.Schema.GraphQL.WrappedDescriptions.Read(
                    Encoding.UTF8.GetString(bytes)
                )
            );
        }
        catch (GraphQLParser.Exceptions.GraphQLParserException ex)
        {
            throw new InvalidOperationException(
                $"{fileName} is not valid GraphQL SDL: {ex.Description} "
                    + string.Create(
                        System.Globalization.CultureInfo.InvariantCulture,
                        $"(line {ex.Location.Line}, column {ex.Location.Column})."
                    ),
                ex
            );
        }
        foreach (var definition in document.Definitions)
            schema.Collect(definition);
        schema.CheckNames();
        schema.Fields = schema.RootFields();
        schema.CheckTypes();
        if (schema._problems.Count > 0)
            throw new InvalidOperationException(
                $"{fileName} cannot be served as a contract schema:"
                    + Environment.NewLine
                    + string.Join(
                        Environment.NewLine,
                        schema._problems.Distinct(StringComparer.Ordinal).Select(p => "  - " + p)
                    )
            );
        return schema;
    }

    public bool IsRoot(string name) =>
        string.Equals(name, QueryType, StringComparison.Ordinal)
        || string.Equals(name, MutationType, StringComparison.Ordinal)
        || string.Equals(name, SubscriptionType, StringComparison.Ordinal);

    public GraphQLInputObjectTypeDefinition? Input(string name) => _inputs.GetValueOrDefault(name);

    /// <summary>Whether <paramref name="name"/> is one of the built-in scalars a contract serves.</summary>
    public static bool IsScalar(string name) => Scalars.Contains(name);

    /// <summary>The innermost named type of <paramref name="type"/>.</summary>
    public static string NamedType(GraphQLType type) =>
        type switch
        {
            GraphQLNonNullType nonNull => NamedType(nonNull.Type),
            GraphQLListType list => NamedType(list.Type),
            GraphQLNamedType named => named.Name.StringValue,
            _ => "",
        };

    /// <summary>
    /// The C# member a schema field or argument is written as: its PascalCase name, or that with <c>Value</c> after
    /// it when it would take its record's name or a member every record has.
    /// </summary>
    public static string MemberName(string wire, string record)
    {
        var name = NamingConventions.ToPascalCase(wire);
        return
            string.Equals(name, record, StringComparison.Ordinal)
            || name
                is "Clone"
                    or "Deconstruct"
                    or "EqualityContract"
                    or "Equals"
                    or "GetHashCode"
                    or "GetType"
                    or "MemberwiseClone"
                    or "PrintMembers"
                    or "ReferenceEquals"
                    or "ToString"
            ? name + "Value"
            : name;
    }

    /// <summary>Whether the member <paramref name="member"/> is read and written as <paramref name="wire"/> without a name of its own.</summary>
    public static bool NamedByPolicy(string member, string wire) =>
        string.Equals(
            JsonNamingPolicy.CamelCase.ConvertName(member),
            wire,
            StringComparison.Ordinal
        );

    /// <summary>The C# member of an enum value: the value in PascalCase (<c>PULL_REQUEST</c> is <c>PullRequest</c>).</summary>
    public static string EnumMember(string wire) => NamingConventions.ToPascalCase(wire);

    private void Collect(ASTNode definition)
    {
        switch (definition)
        {
            case GraphQLSchemaDefinition schemaDefinition:
                foreach (var root in schemaDefinition.OperationTypes)
                    SetRoot(root.Operation, root.Type?.Name.StringValue);
                break;
            case GraphQLObjectTypeDefinition objectType:
                if (Declares(objectType.Name.StringValue))
                    _objects[objectType.Name.StringValue] = objectType;
                break;
            case GraphQLInputObjectTypeDefinition inputType:
                if (Declares(inputType.Name.StringValue))
                    _inputs[inputType.Name.StringValue] = inputType;
                break;
            case GraphQLEnumTypeDefinition enumType:
                if (Declares(enumType.Name.StringValue))
                    _enums[enumType.Name.StringValue] = enumType;
                break;
            case GraphQLDirectiveDefinition:
                break;
            default:
                _problems.Add(
                    $"it declares a {definition.Kind}: a contract schema serves object, input and enum types and "
                        + "the built-in scalars (String, ID, Int, Float, Boolean), not interfaces, unions, custom "
                        + "scalars or extensions."
                );
                break;
        }
    }

    // A type is declared once, and never under a built-in scalar's name: the host reads the file with one entry per
    // type name and refuses a second at startup, so the generator refuses it first rather than keep the last.
    private bool Declares(string name)
    {
        if (Scalars.Contains(name))
            _problems.Add(
                $"the type {name} is a built-in scalar, which a contract schema cannot redeclare."
            );
        else if (
            _objects.ContainsKey(name)
            || _inputs.ContainsKey(name)
            || _enums.ContainsKey(name)
        )
            _problems.Add($"the type {name} is declared twice.");
        else
            return true;
        return false;
    }

    private void SetRoot(OperationType operation, string? typeName)
    {
        if (typeName is null)
            return;
        if (operation == OperationType.Query)
            QueryType = typeName;
        else if (operation == OperationType.Mutation)
            MutationType = typeName;
        else
            SubscriptionType = typeName;
    }

    // Every type and enum value must make a C# name, unique in any case, since each is a file under Models/.
    private void CheckNames()
    {
        var types = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (
            var name in Objects
                .Select(o => o.Name.StringValue)
                .Concat(_inputs.Keys)
                .Concat(_enums.Keys)
        )
        {
            var pascal = NamingConventions.ToPascalCase(name);
            if (!SchemaNames.IsIdentifier(pascal))
                _problems.Add($"the type {name} does not make a C# name.");
            else if (types.TryGetValue(pascal, out var other))
                _problems.Add($"the types {other} and {name} both make the C# name {pascal}.");
            else
                types[pascal] = name;
        }
        foreach (var enumType in _enums.Values)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var value in enumType.Values?.Items ?? [])
            {
                if (!seen.Add(value.Name.StringValue))
                    _problems.Add(
                        $"the enum value {enumType.Name.StringValue}.{value.Name.StringValue} is declared twice."
                    );
                CheckEnumValue(enumType.Name.StringValue, value.Name.StringValue);
            }
        }
    }

    // The host writes an enum member in UPPER_SNAKE: a value it cannot spell that way cannot be answered.
    private void CheckEnumValue(string enumName, string wire)
    {
        var member = EnumMember(wire);
        if (
            !SchemaNames.IsIdentifier(member)
            || !string.Equals(
                JsonNamingPolicy.SnakeCaseUpper.ConvertName(member),
                wire,
                StringComparison.Ordinal
            )
        )
            _problems.Add(
                $"the enum value {enumName}.{wire} is not written in UPPER_SNAKE, the spelling a contract schema "
                    + "answers an enum in (PULL_REQUEST for PullRequest)."
            );
    }

    private void CheckTypes()
    {
        foreach (var objectType in _objects.Values)
        {
            var root = IsRoot(objectType.Name.StringValue);
            foreach (var field in objectType.Fields?.Items ?? [])
            {
                var coordinate = $"{objectType.Name.StringValue}.{field.Name.StringValue}";
                if (!root && field.Arguments is { Items.Count: > 0 })
                    _problems.Add(
                        $"{coordinate} takes arguments; in a contract schema only a root field may (its train reads them)."
                    );
                CheckNamed(coordinate, field.Type, input: false);
                foreach (var argument in field.Arguments?.Items ?? [])
                    CheckNamed(
                        $"{coordinate}({argument.Name.StringValue})",
                        argument.Type,
                        input: true
                    );
            }
            CheckMembers(objectType.Name.StringValue, objectType.Fields?.Items.Select(f => f.Name));
        }
        foreach (var inputType in _inputs.Values)
        {
            foreach (var field in inputType.Fields?.Items ?? [])
                CheckNamed(
                    $"{inputType.Name.StringValue}.{field.Name.StringValue}",
                    field.Type,
                    input: true
                );
            CheckMembers(inputType.Name.StringValue, inputType.Fields?.Items.Select(f => f.Name));
        }
    }

    // A value's type must be one the file declares, and one its position may hold: a root type is never a value
    // (no record is written for it), an object type is never read in (an argument or an input field), and an input
    // type is never answered.
    private void CheckNamed(string where, GraphQLType type, bool input)
    {
        var named = NamedType(type);
        if (IsRoot(named) && _objects.ContainsKey(named))
            _problems.Add(
                $"{where} is the root type {named}; a contract schema answers a root type only at the root, so no "
                    + "field or argument may be one."
            );
        else if (input && _objects.ContainsKey(named))
            _problems.Add(
                $"{where} is the object type {named}, which an input position (an argument or an input field) "
                    + "cannot hold: declare an input type for it."
            );
        else if (!input && _inputs.ContainsKey(named))
            _problems.Add(
                $"{where} is the input type {named}, which an output position (a field of an object type) cannot "
                    + "answer: declare an object type for it."
            );
        else if (
            !IsScalar(named)
            && !_objects.ContainsKey(named)
            && !_inputs.ContainsKey(named)
            && !_enums.ContainsKey(named)
        )
            _problems.Add(
                $"{where} is {named}, which is not a built-in scalar (String, ID, Int, Float, Boolean) or a type "
                    + "the file declares."
            );
    }

    // Two fields of one type that make the same C# member.
    private void CheckMembers(string typeName, IEnumerable<GraphQLName>? names) =>
        CheckMembers(
            NamingConventions.ToPascalCase(typeName),
            names,
            "field",
            name => $"{typeName}.{name}"
        );

    // Two values of the record `record` that make the same C# member; `named` names a value as the file does.
    private void CheckMembers(
        string record,
        IEnumerable<GraphQLName>? names,
        string what,
        Func<string, string> named
    )
    {
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in names ?? [])
        {
            var member = MemberName(name.StringValue, record);
            if (!SchemaNames.IsIdentifier(member))
                _problems.Add($"the {what} {named(name.StringValue)} does not make a C# name.");
            else if (!seen.TryAdd(member, name.StringValue))
                _problems.Add(
                    $"the {what}s {named(seen[member])} and {named(name.StringValue)} both make the C# member {member}."
                );
        }
    }

    private List<ContractRootField> RootFields()
    {
        var fields = new List<ContractRootField>();
        // Each train name, by the coordinate it was made from, in any case: each is a folder and a ManifestNames
        // constant. A subscription's topic train takes its name with Topic after it.
        var operations = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var topics = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (
            var (typeName, kind) in new[]
            {
                (QueryType, OperationKind.Query),
                (MutationType, OperationKind.Mutation),
                (SubscriptionType, OperationKind.Subscription),
            }
        )
        foreach (var field in _objects.GetValueOrDefault(typeName)?.Fields?.Items ?? [])
            if (RootField(typeName, kind, field, operations, topics) is { } root)
                fields.Add(root);
        return fields;
    }

    private ContractRootField? RootField(
        string typeName,
        OperationKind kind,
        GraphQLFieldDefinition field,
        Dictionary<string, string> operations,
        Dictionary<string, string> topics
    )
    {
        var wire = field.Name.StringValue;
        var coordinate = $"{typeName}.{wire}";
        var operation = NamingConventions.ToPascalCase(wire);
        if (TopicClash(coordinate, operation, topics))
            return null;
        // A query and a subscription of one name (session and session) are told apart by their kind.
        if (operations.ContainsKey(operation))
            operation += kind;
        if (!SchemaNames.IsIdentifier(operation) || !operations.TryAdd(operation, coordinate))
        {
            _problems.Add($"{coordinate} does not make a train name of its own ({operation}).");
            return null;
        }
        if (kind == OperationKind.Subscription)
        {
            var topic = operation + "Topic";
            if (operations.TryGetValue(topic, out var other))
            {
                AddTopicClash(other, coordinate, topic);
                return null;
            }
            topics[topic] = coordinate;
        }
        var unwrapped = Unwrapped(field);
        // The arguments are written as the record <Operation>Input, unless the train takes the one input object.
        if (unwrapped is null)
            CheckMembers(
                $"{operation}Input",
                field.Arguments?.Items.Select(a => a.Name),
                "argument",
                name => $"{coordinate}({name})"
            );
        return new ContractRootField(
            kind,
            coordinate,
            field,
            operation,
            NamingConventions.DeriveGroupName(wire),
            unwrapped,
            kind == OperationKind.Mutation
                ? IdempotencyKey(field.Arguments?.Items ?? [], "", 0)
                : null
        );
    }

    // A root field whose train name is the topic train name of a subscription: both would be ManifestNames.<Name>.
    private bool TopicClash(string coordinate, string operation, Dictionary<string, string> topics)
    {
        if (!topics.TryGetValue(operation, out var subscription))
            return false;
        AddTopicClash(coordinate, subscription, operation);
        return true;
    }

    private void AddTopicClash(string coordinate, string subscription, string name) =>
        _problems.Add(
            $"{coordinate} and the topic train of {subscription} both make {name}, the name of a train and "
                + "its ManifestNames constant: rename one of the fields."
        );

    // The type of the field's only argument, when it is named `input` and is an input object, as the host unwraps it.
    private GraphQLType? Unwrapped(GraphQLFieldDefinition field) =>
        field.Arguments?.Items is [var only]
        && string.Equals(only.Name.StringValue, "input", StringComparison.Ordinal)
        && _inputs.ContainsKey(NamedType(only.Type))
            ? only.Type
            : null;

    private static bool IsKeyType(GraphQLType type) =>
        type is GraphQLNonNullType { Type: GraphQLNamedType named }
        && named.Name.StringValue is "ID" or "String";

    // The path of a non-null ID or String named idempotencyKey: an argument first, then through input objects in order.
    private string? IdempotencyKey(
        IEnumerable<GraphQLInputValueDefinition> values,
        string prefix,
        int depth
    )
    {
        var list = values.ToList();
        foreach (var value in list)
            if (
                string.Equals(value.Name.StringValue, "idempotencyKey", StringComparison.Ordinal)
                && IsKeyType(value.Type)
            )
                return prefix + value.Name.StringValue;
        if (depth >= 4)
            return null;
        foreach (var value in list)
            if (
                (value.Type is GraphQLNonNullType nonNull ? nonNull.Type : value.Type)
                    is GraphQLNamedType named
                && _inputs.GetValueOrDefault(named.Name.StringValue) is { Fields: { } inner }
                && IdempotencyKey(inner.Items, $"{prefix}{value.Name.StringValue}.", depth + 1)
                    is { } path
            )
                return path;
        return null;
    }
}
