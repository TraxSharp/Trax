namespace Trax.Cli.Models;

public enum OperationKind
{
    Query,
    Mutation,

    /// <summary>A subscription field: served only from a contract schema (<c>trax generate --contract</c>).</summary>
    Subscription,
}
