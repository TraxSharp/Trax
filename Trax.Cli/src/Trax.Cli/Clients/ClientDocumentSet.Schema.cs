using GraphQLParser.AST;

namespace Trax.Cli.Clients;

internal sealed partial class ClientDocumentSet
{
    /// <summary>
    /// Reads and checks documents written against a schema the app does not host (<c>trax client --schema</c>): one
    /// named operation per file and no directive, since the typed result reads every field it selects; any root
    /// fields of the query or mutation type, and exactly one of the subscription type, as GraphQL allows. Every
    /// field, argument, variable and fragment is checked against the schema, and no document gets an id: a host it
    /// does not belong to registers none of them, so each is sent as text. Every refusal is reported at once.
    /// </summary>
    /// <exception cref="InvalidOperationException">A file breaks a rule.</exception>
    public static ClientDocumentSet ReadSchema(
        IReadOnlyList<ClientDocumentFile> files,
        SdlTypes types,
        OperationsRoots roots
    ) =>
        Read(
            files,
            types,
            (file, operation, checker) => SchemaOperation(file, operation, types, roots, checker),
            (_, _) => ""
        );

    private static ClientOperation? SchemaOperation(
        ClientDocumentFile file,
        GraphQLOperationDefinition operation,
        SdlTypes types,
        OperationsRoots roots,
        Checker checker
    )
    {
        var errors = checker.Errors;
        var before = errors.Count;
        if (operation.Name is not { } nameNode)
        {
            errors.Add(
                At(
                    file,
                    operation,
                    "the operation has no name; name it, and the generated method is named after it."
                )
            );
            return null;
        }
        var name = nameNode.StringValue;
        if (HasDirective(operation))
        {
            errors.Add(
                At(
                    file,
                    operation,
                    $"'{name}' uses a directive; the typed result reads every field it selects, so it uses none."
                )
            );
            return null;
        }
        if (SchemaRootOf(file, operation, name, types, roots, errors) is not { } rootType)
            return null;
        var fields = operation.SelectionSet.Selections.OfType<GraphQLField>().ToList();

        if (Variables(file, name, operation, errors) is not { } variables)
            return null;
        var scope = new Scope(file, variables);
        checker.Begin(operation);
        checker.Root(scope, operation.SelectionSet, rootType);
        RefuseUnusedVariables(file, name, variables, scope, errors);

        return errors.Count == before
            ? new ClientOperation(
                name,
                file.Source,
                operation,
                fields.FirstOrDefault()?.Name.StringValue ?? "",
                [],
                "",
                ""
            )
            : null;
    }

    // The root type the operation is answered from, or null (with the error) when the schema has none, or when a
    // subscription selects anything but one field.
    private static string? SchemaRootOf(
        ClientDocumentFile file,
        GraphQLOperationDefinition operation,
        string name,
        SdlTypes types,
        OperationsRoots roots,
        List<string> errors
    )
    {
        var rootType = operation.Operation switch
        {
            OperationType.Mutation => roots.Mutation,
            OperationType.Subscription => roots.Subscription,
            _ => roots.Query,
        };
        if (types.Definition(rootType) is not GraphQLObjectTypeDefinition)
        {
            errors.Add(
                At(
                    file,
                    operation,
                    $"'{name}' is a {operation.Operation.ToString().ToLowerInvariant()}, and the schema has no {rootType}."
                )
            );
            return null;
        }
        var fields = operation.SelectionSet.Selections.OfType<GraphQLField>().ToList();
        if (
            operation.Operation == OperationType.Subscription
            && (fields.Count != 1 || operation.SelectionSet.Selections.Count != 1)
        )
        {
            errors.Add(
                At(file, operation, $"'{name}' is a subscription, which selects exactly one field.")
            );
            return null;
        }

        return rootType;
    }
}
