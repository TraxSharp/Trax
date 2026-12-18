using System.Text;
using GraphQLParser.AST;

namespace Trax.Cli.Clients;

internal sealed partial class ClientGenerator
{
    private sealed partial class CSharpWriter
    {
        // The object type the manifest's types hold under `name`, or a refusal naming who answers with it.
        private GraphQLObjectTypeDefinition ObjectTypeNamed(string name, string owner) =>
            types.Definition(name) as GraphQLObjectTypeDefinition
            ?? throw new InvalidOperationException(
                $"The manifest's types do not hold the object type {name}, which {owner} answers with. Export the "
                    + "manifest again from the host."
            );

        // The record a selection on objectType reads into, named `name`, and every record below it, parents first.
        private void AppendRecords(
            StringBuilder sb,
            GraphQLObjectTypeDefinition objectType,
            GraphQLSelectionSet? selection,
            string name,
            string summary,
            string owner
        )
        {
            var records = new List<(string Name, string Summary, string Body)>();
            ObjectRecord(objectType, selection, name, summary, owner, records);
            foreach (var (record, text, body) in records)
            {
                sb.Append('\n');
                sb.Append($"/// <summary>{text}</summary>\n");
                sb.Append($"internal sealed record {record}\n{{\n").Append(body).Append("}\n");
            }
        }

        // The variables record of an operation, claimed as <name>Variables, or TraxNoVariables when it declares none.
        private string VariablesRecord(
            StringBuilder sb,
            GraphQLOperationDefinition operation,
            List<GraphQLVariableDefinition> variables,
            string name,
            string owner
        )
        {
            if (variables.Count == 0)
                return $"{Client}TraxNoVariables";
            var variablesType = names.Claim($"{name}Variables", $"the variables of {owner}");
            sb.Append('\n');
            sb.Append(
                $"/// <summary>The variables {Doc(operation.Name?.StringValue ?? name)} takes.</summary>\n"
            );
            Record(
                sb,
                variablesType,
                variables.Select(v =>
                    (v.Variable.Name.StringValue, v.Type, v.DefaultValue is not null, (string?)null)
                )
            );
            return variablesType;
        }

        // A descriptor on the documents class: the document by its registered id, read at `path`.
        private static string PathDescriptor(
            string name,
            GraphQLOperationDefinition operation,
            string id,
            string text,
            string variablesType,
            string resultType,
            IReadOnlyList<string> path,
            string summary
        )
        {
            var kind = operation.Operation switch
            {
                OperationType.Mutation => "Mutation",
                OperationType.Subscription => "Subscription",
                _ => "Query",
            };
            var sb = new StringBuilder();
            sb.Append($"{Indent}/// <summary>{summary}</summary>\n");
            sb.Append(
                $"{Indent}public static readonly {Client}TraxDocument<{variablesType}, {resultType}> {name} = new(\n"
                    + $"{Indent}{Indent}{Literal(operation.Name?.StringValue ?? name)},\n"
                    + $"{Indent}{Indent}{Client}TraxOperationKind.{kind},\n"
                    + $"{Indent}{Indent}{Literal(id)},\n"
                    + $"{Indent}{Indent}{Literal(text)}\n"
                    + $"{Indent})\n"
                    + $"{Indent}{{\n"
                    + $"{Indent}{Indent}ResultPath = [{string.Join(", ", path.Select(Literal))}],\n"
                    + $"{Indent}}};\n"
            );
            return sb.ToString();
        }

        /// <summary>
        /// The parameters of a method that sends an operation, one per variable, and the expression of its variables.
        /// A variable that must be given is a parameter that must be; any other may be left out, and is then left out
        /// of what is sent. <c>requestId</c>, the key a host answers a repeated request by, is a new one when left out.
        /// </summary>
        private (IReadOnlyList<string> Parameters, string Value) Parameters(
            List<GraphQLVariableDefinition> variables,
            string variablesType
        )
        {
            if (variables.Count == 0)
                return ([], $"{Client}TraxNoVariables.Instance");
            var claimed = new Names(rename: "Rename the variable.");
            claimed.Claim("cancellationToken", "the method's cancellation token");
            var required = new List<string>();
            var optional = new List<string>();
            var assignments = new List<string>();
            foreach (var variable in variables)
            {
                var wire = variable.Variable.Name.StringValue;
                var parameter = claimed.Claim(
                    CSharp.IsKeyword(wire) ? "@" + wire : wire,
                    $"the variable {wire}"
                );
                var property = CSharp.Member(wire, variablesType);
                var inner = Nullable(InputType(variable.Type), variable.Type);
                if (
                    string.Equals(wire, "requestId", StringComparison.Ordinal)
                    && string.Equals(inner, "string", StringComparison.Ordinal)
                )
                {
                    optional.Add($"string? {parameter} = null");
                    assignments.Add($"{property} = {parameter} ?? NewRequestId()");
                }
                else if (variable.Type is GraphQLNonNullType && variable.DefaultValue is null)
                {
                    required.Add($"{InputType(variable.Type)} {parameter}");
                    assignments.Add($"{property} = {parameter}");
                }
                else
                {
                    optional.Add(
                        $"{(inner.EndsWith('?') ? inner : inner + "?")} {parameter} = null"
                    );
                    assignments.Add(
                        $"{property} = {parameter} is {{ }} given{property} ? given{property} : default({Client}Optional<{inner}>)"
                    );
                }
            }
            return (
                [.. required, .. optional],
                $"new {variablesType} {{ {string.Join(", ", assignments)} }}"
            );
        }

        // A method of a generated class over `_client`: it sends the document, or follows it for a subscription.
        private static void AppendMethod(StringBuilder sb, ManifestMethod method)
        {
            var returns = method.Subscription
                ? $"global::System.Collections.Generic.IAsyncEnumerable<{Client}TraxStreamEvent<{method.ResultType}>>"
                : $"global::System.Threading.Tasks.Task<{Client}TraxAnswer<{method.ResultType}>>";
            sb.Append('\n');
            sb.Append($"{Indent}/// <summary>{method.Summary}</summary>\n");
            sb.Append($"{Indent}public {returns} {method.Name}(\n");
            foreach (var parameter in method.Parameters)
                sb.Append($"{Indent}{Indent}{parameter},\n");
            sb.Append(
                $"{Indent}{Indent}global::System.Threading.CancellationToken cancellationToken = default\n"
                    + $"{Indent}) =>\n"
                    + $"{Indent}{Indent}_client.{(method.Subscription ? "SubscribeAsync" : "SendAsync")}("
                    + $"{method.Document}, {method.Value}, cancellationToken);\n"
            );
        }

        // A selection as text, so two documents can be told to select the same.
        private static string Canon(GraphQLSelectionSet? selection) =>
            selection is null
                ? ""
                : "{"
                    + string.Join(
                        ' ',
                        selection.Selections.Select(s =>
                            s switch
                            {
                                GraphQLField f => (
                                    f.Alias is { } alias ? alias.Name.StringValue + ":" : ""
                                )
                                    + f.Name.StringValue
                                    + Canon(f.SelectionSet),
                                GraphQLFragmentSpread spread => "..."
                                    + spread.FragmentName.Name.StringValue,
                                GraphQLInlineFragment inline => "... on "
                                    + inline.TypeCondition?.Type.Name.StringValue
                                    + Canon(inline.SelectionSet),
                                _ => "?",
                            }
                        )
                    )
                    + "}";

        // One method of a generated class: what it says, answers and sends.
        private sealed record ManifestMethod(
            string Summary,
            bool Subscription,
            string ResultType,
            string Name,
            IReadOnlyList<string> Parameters,
            string Document,
            string Value
        );
    }
}
