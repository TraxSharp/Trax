namespace Trax.Cli.Clients;

/// <summary>One method of the typed client <c>trax client --schema</c> writes: the document it sends or follows.</summary>
/// <param name="Operation">The document's operation.</param>
/// <param name="Document">The descriptor's full name, <c>global::</c>-qualified.</param>
/// <param name="Name">The method's name.</param>
/// <param name="HasVariables">Whether the document declares variables.</param>
/// <param name="VariablesType">The variables record, or <c>TraxNoVariables</c>.</param>
/// <param name="ResultType">The result record.</param>
/// <param name="Subscription">Whether the document is a subscription, followed rather than sent.</param>
/// <param name="Required">Whether a variable must be given (non-null with no default).</param>
internal sealed record ClientMethod(
    ClientOperation Operation,
    string Document,
    string Name,
    bool HasVariables,
    string VariablesType,
    string ResultType,
    bool Subscription,
    bool Required
);
