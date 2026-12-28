using Trax.StateMachine;

namespace Trax.Cli.Clients;

/// <summary>
/// What <c>trax client --target dotnet --manifest</c> generates from: the host's client manifest, the documents the app
/// wrote against it, and the client's name.
/// </summary>
/// <param name="Manifest">The host's client manifest.</param>
/// <param name="Documents">The <c>.graphql</c> files that reach the host's trains and query models, or null.</param>
/// <param name="Name">The client's name: <c>Shop</c> writes <c>ShopClient</c> and <c>ShopDocuments</c>.</param>
internal sealed record ManifestCSharpOptions(
    ClientManifest Manifest,
    IReadOnlyList<ClientDocumentFile>? Documents,
    string Name
);
