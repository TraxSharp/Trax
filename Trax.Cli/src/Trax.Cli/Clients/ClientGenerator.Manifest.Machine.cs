using System.Text;
using GraphQLParser.AST;
using Trax.StateMachine;

namespace Trax.Cli.Clients;

internal sealed partial class ClientGenerator
{
    private sealed partial class CSharpWriter
    {
        // What the host names the type a machine's push answers with, and the one discard answers with.
        private const string DiscardResultType = "MachineDiscardResult";

        /// <summary>
        /// A machine's file: its snapshot (the record every operation but discard and the push answers, read from
        /// what <c>get</c> selects), the records of its push and of discard, the variables of each operation, their
        /// descriptors, and the class <c>&lt;Machine&gt;Machine</c> with a method per operation. An event's method is
        /// named after it, so an event renamed on the host is a compile error in the code that sends it.
        /// </summary>
        public string Machine(string @namespace, ClientManifestMachine machine, string pascal)
        {
            var owner = $"the machine {machine.Id}";
            var className = names.Claim($"{pascal}Machine", owner);
            var snapshot = names.Claim($"{pascal}Snapshot", owner);
            var field = TypeScript.Camel(machine.Id);
            var get =
                machine.Documents.SingleOrDefault(d =>
                    string.Equals(d.Operation, "get", StringComparison.Ordinal)
                )
                ?? throw new InvalidOperationException(
                    $"The manifest lists no get document for {owner}. Export the manifest again from the host."
                );
            var selection = SelectionTypes.SelectionAt(
                Operation(get, owner),
                ["machines", field, "get"],
                owner
            );
            var sb = Header(@namespace);
            AppendRecords(
                sb,
                ObjectTypeNamed($"{pascal}MachineResult", owner),
                selection,
                snapshot,
                $"An instance of '{Doc(machine.Id)}' as the host answers it: its state and context, or the problem the operation was refused with.",
                owner
            );
            _machineMembers.Add((_methods.Claim(pascal, owner), className, machine.Id));
            var members = new Names(rename: "Rename one of them on the host.");
            members.Claim(className, "the class itself");
            members.Claim("NewRequestId", "the class's request ids");
            var writing = new MachineWriting(
                @namespace,
                machine,
                pascal,
                field,
                snapshot,
                Canon(selection),
                members,
                sb,
                new StringBuilder(),
                new StringBuilder()
            );
            foreach (
                var document in machine.Documents.OrderBy(d => d.Operation, StringComparer.Ordinal)
            )
                AppendMachineOperation(writing, document);
            sb.Append('\n').Append($"internal static partial class {_documentsClass}\n{{\n");
            sb.Append(writing.Descriptors).Append("}\n");
            AppendMachineClass(sb, machine, className, writing.Methods);
            return sb.ToString();
        }

        // One operation of the machine: its records and variables into the file, its descriptor and its method.
        private void AppendMachineOperation(MachineWriting w, ClientManifestDocument document)
        {
            var owner = $"the {document.Operation} document of the machine {w.Machine.Id}";
            var operation = Operation(document, owner);
            var name = CSharp.TypeName(
                operation.Name?.StringValue
                    ?? throw new InvalidOperationException(
                        $"The {owner} has no name. Export the manifest again from the host."
                    )
            );
            var (path, resultType, summary) = MachineResult(w, document, operation, owner);
            var subscription = operation.Operation == OperationType.Subscription;
            var variables = operation.Variables?.Items ?? [];
            var variablesType = VariablesRecord(w.Records, operation, variables, name, owner);
            _fields.Claim(name, owner);
            if (w.Descriptors.Length > 0)
                w.Descriptors.Append('\n');
            w.Descriptors.Append(
                PathDescriptor(
                    name,
                    operation,
                    document.Id,
                    document.Document,
                    variablesType,
                    resultType,
                    path,
                    $"The {Doc(document.Operation)} document of the machine '{Doc(w.Machine.Id)}', by the id the host registered."
                )
            );
            var (parameters, value) = Parameters(variables, variablesType);
            AppendMethod(
                w.Methods,
                new ManifestMethod(
                    summary,
                    subscription,
                    resultType,
                    w.Members.Claim($"{CSharp.TypeName(document.Operation)}Async", owner),
                    parameters,
                    $"global::{w.Namespace}.{_documentsClass}.{name}",
                    value
                )
            );
        }

        // The path to what the operation answers, the record it is read into, and its method's summary.
        private (string[] Path, string Result, string Summary) MachineResult(
            MachineWriting w,
            ClientManifestDocument document,
            GraphQLOperationDefinition operation,
            string owner
        )
        {
            var id = Doc(w.Machine.Id);
            switch (document.Operation)
            {
                case "changed":
                    var root = operation.SelectionSet.Selections is [GraphQLField single]
                        ? single.Name.StringValue
                        : throw new InvalidOperationException(
                            $"The {owner} does not select one field. Export the manifest again from the host."
                        );
                    var change = names.Claim($"{w.Pascal}Change", owner);
                    AppendRecords(
                        w.Records,
                        ObjectTypeNamed($"{w.Pascal}MachineChange", owner),
                        SelectionTypes.SelectionAt(operation, [root], owner),
                        change,
                        $"One event of the push of '{id}': the instance's whole snapshot, or the end of the stream.",
                        owner
                    );
                    return (
                        [root],
                        change,
                        $"Follows the instance <c>id</c> of '{id}': an event each time it changes, for as long as the stream is read. The last event is <c>Ended</c>, whose <c>Reason</c> says why."
                    );
                case "discard":
                    var discarded = names.Claim($"{w.Pascal}Discarded", owner);
                    string[] path = ["machines", w.Field, "discard"];
                    AppendRecords(
                        w.Records,
                        ObjectTypeNamed(DiscardResultType, owner),
                        SelectionTypes.SelectionAt(operation, path, owner),
                        discarded,
                        $"What discarding an instance of '{id}' answers.",
                        owner
                    );
                    return (path, discarded, $"Discards the instance <c>id</c> of '{id}'.");
                default:
                    return SnapshotResult(w, document, operation, owner);
            }
        }

        // Start, get and every event answer the snapshot, so each must select what get selects.
        private static (string[] Path, string Result, string Summary) SnapshotResult(
            MachineWriting w,
            ClientManifestDocument document,
            GraphQLOperationDefinition operation,
            string owner
        )
        {
            string[] path = ["machines", w.Field, document.Operation];
            if (
                !string.Equals(
                    Canon(SelectionTypes.SelectionAt(operation, path, owner)),
                    w.SnapshotCanon,
                    StringComparison.Ordinal
                )
            )
                throw new InvalidOperationException(
                    $"The {owner} does not select what its get document selects, so the two cannot share a "
                        + "snapshot. Export the manifest again from the host."
                );
            var id = Doc(w.Machine.Id);
            var summary = document.Operation switch
            {
                "start" =>
                    $"Starts an instance of '{id}'. The answer is its snapshot, with the id the host gave it, or the problem the start was refused with. A <c>requestId</c> sent again is answered as the first time; a new one is made when it is left out.",
                "get" =>
                    $"Reads the instance <c>id</c> of '{id}': its snapshot, or the problem the read was refused with.",
                _ =>
                    $"Sends the event {Doc(document.Operation)} to the instance <c>id</c> of '{id}'. The answer is its snapshot after it, or the problem it was refused with. A <c>requestId</c> sent again is answered as the first time; a new one is made when it is left out.",
            };
            return (path, w.Snapshot, summary);
        }

        private static void AppendMachineClass(
            StringBuilder sb,
            ClientManifestMachine machine,
            string className,
            StringBuilder methods
        )
        {
            sb.Append('\n');
            sb.Append(
                $"/// <summary>The machine '{Doc(machine.Id)}' on the host: a method per operation, each sent by the id the host registered.</summary>\n"
            );
            sb.Append($"internal sealed class {className}\n{{\n");
            sb.Append($"{Indent}private readonly {Client}TraxClient _client;\n\n");
            sb.Append(
                $"{Indent}/// <summary>The machine, sent through <paramref name=\"client\"/>.</summary>\n"
            );
            sb.Append(
                $"{Indent}public {className}({Client}TraxClient client) =>\n"
                    + $"{Indent}{Indent}_client = client ?? throw new global::System.ArgumentNullException(nameof(client));\n"
            );
            sb.Append(methods);
            sb.Append('\n');
            sb.Append(
                $"{Indent}private static string NewRequestId() =>\n"
                    + $"{Indent}{Indent}global::System.Guid.NewGuid().ToString(\"N\", global::System.Globalization.CultureInfo.InvariantCulture);\n"
            );
            sb.Append("}\n");
        }

        // What writing one machine's file carries from operation to operation.
        private sealed record MachineWriting(
            string Namespace,
            ClientManifestMachine Machine,
            string Pascal,
            string Field,
            string Snapshot,
            string SnapshotCanon,
            Names Members,
            StringBuilder Records,
            StringBuilder Descriptors,
            StringBuilder Methods
        );
    }
}
