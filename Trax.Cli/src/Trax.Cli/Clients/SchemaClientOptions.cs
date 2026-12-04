namespace Trax.Cli.Clients;

/// <summary>
/// What <c>trax client --schema</c> generates from: a schema the app calls but does not host, and the documents the
/// app wrote against it.
/// </summary>
/// <param name="Schema">The schema, as SDL.</param>
/// <param name="Documents">The <c>.graphql</c> files the app wrote.</param>
/// <param name="Name">The client's name: <c>Tracker</c> writes <c>ITrackerClient</c>, <c>TrackerClient</c> and
/// <c>TrackerDocuments</c>.</param>
internal sealed record SchemaClientOptions(
    string Schema,
    IReadOnlyList<ClientDocumentFile> Documents,
    string Name
);
