using HotChocolate.Language;

namespace Trax.Api.GraphQL.Contracts;

/// <summary>A contract schema's document, parsed once, with its types looked up by name.</summary>
internal sealed class ContractDocument
{
    private readonly Dictionary<string, ObjectTypeDefinitionNode> _objects;
    private readonly Dictionary<string, InputObjectTypeDefinitionNode> _inputs;
    private readonly Dictionary<string, EnumTypeDefinitionNode> _enums;

    private ContractDocument(string sdl, DocumentNode document)
    {
        Sdl = sdl;
        Document = document;
        _objects = document
            .Definitions.OfType<ObjectTypeDefinitionNode>()
            .ToDictionary(d => d.Name.Value, StringComparer.Ordinal);
        _inputs = document
            .Definitions.OfType<InputObjectTypeDefinitionNode>()
            .ToDictionary(d => d.Name.Value, StringComparer.Ordinal);
        _enums = document
            .Definitions.OfType<EnumTypeDefinitionNode>()
            .ToDictionary(d => d.Name.Value, StringComparer.Ordinal);

        var schema = document.Definitions.OfType<SchemaDefinitionNode>().FirstOrDefault();
        QueryType = RootName(schema, OperationType.Query, "Query");
        MutationType = RootName(schema, OperationType.Mutation, "Mutation");
        SubscriptionType = RootName(schema, OperationType.Subscription, "Subscription");
        Unsupported = document
            .Definitions.Where(d =>
                d
                    is InterfaceTypeDefinitionNode
                        or UnionTypeDefinitionNode
                        or ScalarTypeDefinitionNode
                        or ObjectTypeExtensionNode
                        or InterfaceTypeExtensionNode
                        or UnionTypeExtensionNode
                        or InputObjectTypeExtensionNode
                        or EnumTypeExtensionNode
                        or ScalarTypeExtensionNode
                        or SchemaExtensionNode
            )
            .Select(d => d.ToString())
            .ToList();
    }

    /// <summary>The file's text, served as written.</summary>
    public string Sdl { get; }

    /// <summary>The parsed document.</summary>
    public DocumentNode Document { get; }

    public string QueryType { get; }

    public string MutationType { get; }

    public string SubscriptionType { get; }

    /// <summary>Definitions Trax does not serve in a contract: interfaces, unions, custom scalars, extensions.</summary>
    public IReadOnlyList<string> Unsupported { get; }

    /// <summary>Every object type, the root types included.</summary>
    public IEnumerable<ObjectTypeDefinitionNode> Objects => _objects.Values;

    public static ContractDocument Parse(string schemaName, string sdl)
    {
        sdl = WrappedDescriptions.Read(sdl);
        try
        {
            return new ContractDocument(sdl, Utf8GraphQLParser.Parse(sdl));
        }
        catch (SyntaxException ex)
        {
            throw new InvalidOperationException(
                string.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"The contract schema '{schemaName}' does not parse: {ex.Message} (line {ex.Line}, column {ex.Column})."
                ),
                ex
            );
        }
    }

    public bool IsObject(string name) => _objects.ContainsKey(name);

    public bool IsEnum(string name) => _enums.ContainsKey(name);

    public bool IsRoot(string name) =>
        string.Equals(name, QueryType, StringComparison.Ordinal)
        || string.Equals(name, MutationType, StringComparison.Ordinal)
        || string.Equals(name, SubscriptionType, StringComparison.Ordinal);

    public ObjectTypeDefinitionNode? Object(string name) => _objects.GetValueOrDefault(name);

    public InputObjectTypeDefinitionNode? InputObject(string name) =>
        _inputs.GetValueOrDefault(name);

    public EnumTypeDefinitionNode? Enum(string name) => _enums.GetValueOrDefault(name);

    /// <summary>The field a coordinate names, with its type's name, or null.</summary>
    public FieldDefinitionNode? Field(string typeName, string fieldName) =>
        Object(typeName)
            ?.Fields.FirstOrDefault(f =>
                string.Equals(f.Name.Value, fieldName, StringComparison.Ordinal)
            );

    /// <summary>Every root field the file declares, as coordinates.</summary>
    public IEnumerable<(string Type, FieldDefinitionNode Field)> RootFields() =>
        new[] { QueryType, MutationType, SubscriptionType }
            .Select(Object)
            .OfType<ObjectTypeDefinitionNode>()
            .SelectMany(t => t.Fields.Select(f => (t.Name.Value, f)));

    private static string RootName(
        SchemaDefinitionNode? schema,
        OperationType operation,
        string fallback
    ) =>
        schema?.OperationTypes.FirstOrDefault(o => o.Operation == operation)?.Type.Name.Value
        ?? fallback;
}
