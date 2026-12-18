using System.Text;
using GraphQLParser.AST;
using Trax.Core.Extensions;
using Trax.StateMachine;

namespace Trax.Cli.Clients;

internal sealed partial class ClientGenerator
{
    private sealed partial class CSharpWriter
    {
        // The host client's machines, by the property that holds each, and its methods, in the order they were written.
        private readonly List<(string Property, string Class, string Id)> _machineMembers = [];

        private readonly List<ManifestMethod> _manifestMethods = [];

        /// <summary>
        /// A document the app wrote against the host's trains and query models: its variables, the records of what
        /// it answers (the one train it reads, unwrapped, when it reads one train of an object type; else the whole
        /// root), and its descriptor by the id the host registers it under from <c>trax.documents.json</c>.
        /// </summary>
        public string ManifestDocument(
            string @namespace,
            ClientOperation operation,
            string name,
            string owner
        )
        {
            var sb = Header(@namespace);
            var definition = operation.Operation;
            var variables = definition.Variables?.Items ?? [];
            var variablesType = VariablesRecord(sb, definition, variables, name, owner);
            var resultType = names.Claim($"{name}Result", $"the result of {owner}");
            var (objectType, selection, path) = DocumentResult(operation, owner);
            AppendRecords(
                sb,
                objectType,
                selection,
                resultType,
                $"What {Doc(operation.Name)} answers: the fields it selects.",
                owner
            );
            _fields.Claim(name, owner);
            sb.Append('\n').Append($"internal static partial class {_documentsClass}\n{{\n");
            sb.Append(
                    PathDescriptor(
                        name,
                        definition,
                        operation.Id,
                        operation.Text,
                        variablesType,
                        resultType,
                        path,
                        $"The client document {Doc(operation.Name)} ({Doc(operation.Source)}), by the id the host registers it under from {DocumentsFileName}."
                    )
                )
                .Append("}\n");
            var requirements = operation
                .Trains.Select(t => Requirement(t.Train.Requires))
                .Where(r => !string.IsNullOrEmpty(r))
                .Distinct(StringComparer.Ordinal);
            AddManifestMethod(
                string.Join(
                    ' ',
                    [
                        $"Sends {Doc(operation.Name)}; a refusal or a transport failure is in the answer.",
                        .. requirements.Select(Doc),
                    ]
                ),
                resultType,
                _methods.Claim($"{name}Async", owner),
                (variables, variablesType),
                $"global::{@namespace}.{_documentsClass}.{name}"
            );
            return sb.ToString();
        }

        // What a document is read into: its one train, when it reads one whose answer is an object, else its root.
        private (
            GraphQLObjectTypeDefinition Type,
            GraphQLSelectionSet? Selection,
            IReadOnlyList<string> Path
        ) DocumentResult(ClientOperation operation, string owner)
        {
            if (
                operation.Trains is [var single]
                && SdlTypes.ParseType(single.Train.Answer, $"the train '{single.Train.Field}'")
                    is { } answer
                && (answer is GraphQLNonNullType nonNull ? nonNull.Type : answer)
                    is GraphQLNamedType named
                && types.Definition(named.Name.StringValue) is GraphQLObjectTypeDefinition train
            )
                return (train, single.Field.SelectionSet, single.Path);
            return (
                ObjectTypeNamed(
                    operation.Operation.Operation == OperationType.Mutation
                        ? EditorMutation
                        : EditorQuery,
                    owner
                ),
                operation.Operation.SelectionSet,
                []
            );
        }

        /// <summary>
        /// The views the host serves from features: each one's records, read from what its document selects, its
        /// descriptor, and its push's when it has one. The push answers with the view's record when it selects the same.
        /// </summary>
        public string Views(string @namespace, ClientManifest manifest)
        {
            var sb = Header(@namespace);
            var descriptors = new StringBuilder();
            foreach (var view in manifest.Views.OrderBy(v => v.Operation, StringComparer.Ordinal))
            {
                var owner = $"the view {view.Operation}";
                var leaf = ObjectTypeNamed($"{TypeScript.Upper(view.Operation)}View", owner);
                var (result, selection) = AppendViewDocument(
                    sb,
                    descriptors,
                    @namespace,
                    view,
                    leaf,
                    ["views", view.Operation],
                    shared: null,
                    owner
                );
                if (PushOf(manifest, view) is { } push)
                    AppendViewDocument(
                        sb,
                        descriptors,
                        @namespace,
                        push,
                        leaf,
                        path: null,
                        (result, Canon(selection)),
                        $"the push of the view {view.Operation}"
                    );
            }
            sb.Append('\n').Append($"internal static partial class {_documentsClass}\n{{\n");
            sb.Append(descriptors).Append("}\n");
            return sb.ToString();
        }

        // One view document: its records (or the shared record, when it selects the same), descriptor and method. A
        // push has no path given: it is read at its one root field.
        private (string Result, GraphQLSelectionSet? Selection) AppendViewDocument(
            StringBuilder sb,
            StringBuilder descriptors,
            string @namespace,
            ClientManifestDocument document,
            GraphQLObjectTypeDefinition leaf,
            string[]? path,
            (string Result, string Canon)? shared,
            string owner
        )
        {
            var operation = Operation(document, owner);
            var name = CSharp.TypeName(operation.Name?.StringValue ?? "");
            path ??= operation.SelectionSet.Selections is [GraphQLField root]
                ? [root.Name.StringValue]
                : throw new InvalidOperationException(
                    $"The document of {owner} does not select one field. Export the manifest again from the host."
                );
            var selection = SelectionTypes.SelectionAt(operation, path, owner);
            var result =
                shared is { } given
                && string.Equals(given.Canon, Canon(selection), StringComparison.Ordinal)
                    ? given.Result
                    : names.Claim($"{name}Result", $"the result of {owner}");
            if (!string.Equals(result, shared?.Result, StringComparison.Ordinal))
                AppendRecords(
                    sb,
                    leaf,
                    selection,
                    result,
                    $"The view '{Doc(document.Operation)}' as its document selects it.",
                    owner
                );
            var variables = operation.Variables?.Items ?? [];
            var variablesType = VariablesRecord(sb, operation, variables, name, owner);
            _fields.Claim(name, owner);
            if (descriptors.Length > 0)
                descriptors.Append('\n');
            descriptors.Append(
                PathDescriptor(
                    name,
                    operation,
                    document.Id,
                    document.Document,
                    variablesType,
                    result,
                    path,
                    $"The document of {Doc(owner)}, by the id the host registered."
                )
            );
            AddManifestMethod(
                operation.Operation == OperationType.Subscription
                    ? $"Pushes the view '{Doc(document.Operation)}' to you: as it reads now, then again whenever a write changes what it shows you, for as long as the stream is read. A caller who is not one of its readers is refused with <c>FORBIDDEN</c>."
                    : $"Reads the view '{Doc(document.Operation)}' for you: your own instances of each machine it reads, and the system's. A caller who is not one of its readers is refused with <c>FORBIDDEN</c>.",
                result,
                _methods.Claim($"{name}Async", owner),
                (variables, variablesType),
                $"global::{@namespace}.{_documentsClass}.{name}",
                operation.Operation == OperationType.Subscription
            );
            return (result, selection);
        }

        // Adds a method of the client class, which sends the document (or follows it, for a subscription).
        private void AddManifestMethod(
            string summary,
            string result,
            string method,
            (List<GraphQLVariableDefinition> List, string Type) variables,
            string document,
            bool subscription = false
        )
        {
            var (parameters, value) = Parameters(variables.List, variables.Type);
            _manifestMethods.Add(
                new ManifestMethod(
                    summary,
                    subscription,
                    result,
                    method,
                    parameters,
                    document,
                    value
                )
            );
        }

        /// <summary>Claims the client class's own members, before any machine or document takes their names.</summary>
        public void ClaimManifestRuntime()
        {
            _methods.Claim("_client", "the client's field");
            _methods.Claim("NewRequestId", "the client's request ids");
        }

        /// <summary>
        /// The client class: built over a transport or a <c>TraxClient</c>, a property per machine and a method per
        /// document the app wrote and per view.
        /// </summary>
        public string ManifestClient(string @namespace)
        {
            var name = _clientName.NotNull();
            var sb = Header(@namespace);
            sb.Append('\n');
            sb.Append(
                "/// <summary>The host's machines, documents and views, each sent by the id the host registered.</summary>\n"
            );
            sb.Append($"internal sealed class {name}\n{{\n");
            sb.Append($"{Indent}private readonly {Client}TraxClient _client;\n\n");
            sb.Append(
                $"{Indent}/// <summary>A client that sends through <paramref name=\"transport\"/>, reading and writing with <c>TraxJson.Options</c>.</summary>\n"
            );
            sb.Append(
                $"{Indent}public {name}({Client}ITraxTransport transport)\n"
                    + $"{Indent}{Indent}: this(new {Client}TraxClient(transport)) {{ }}\n\n"
            );
            sb.Append(
                $"{Indent}/// <summary>A client that sends through <paramref name=\"client\"/>.</summary>\n"
            );
            sb.Append($"{Indent}public {name}({Client}TraxClient client)\n{Indent}{{\n");
            sb.Append(
                $"{Indent}{Indent}_client = client ?? throw new global::System.ArgumentNullException(nameof(client));\n"
            );
            foreach (var (property, type, _) in _machineMembers)
                sb.Append($"{Indent}{Indent}{property} = new {type}(_client);\n");
            sb.Append($"{Indent}}}\n");
            foreach (var (property, type, id) in _machineMembers)
            {
                sb.Append('\n');
                sb.Append($"{Indent}/// <summary>The machine '{Doc(id)}'.</summary>\n");
                sb.Append($"{Indent}public {type} {property} {{ get; }}\n");
            }
            foreach (var method in _manifestMethods)
                AppendMethod(sb, method);
            sb.Append('\n');
            sb.Append(
                $"{Indent}private static string NewRequestId() =>\n"
                    + $"{Indent}{Indent}global::System.Guid.NewGuid().ToString(\"N\", global::System.Globalization.CultureInfo.InvariantCulture);\n"
            );
            sb.Append("}\n");
            return sb.ToString();
        }
    }
}
