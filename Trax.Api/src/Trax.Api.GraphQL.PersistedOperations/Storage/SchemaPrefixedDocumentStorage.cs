using HotChocolate.Execution;
using HotChocolate.Language;
using HotChocolate.PersistedOperations;

namespace Trax.Api.GraphQL.PersistedOperations.Storage;

/// <summary>
/// One schema's view of the persisted-operation store: a document a client asks for by id is read
/// under <c>{schema}:{id}</c>. A contract schema's documents are uploaded under that prefix, so
/// the store holds every schema's documents and an id never names two.
/// </summary>
internal sealed class SchemaPrefixedDocumentStorage(
    IOperationDocumentStorage inner,
    string schemaName
) : IOperationDocumentStorage
{
    private readonly string _prefix = schemaName + ":";

    public ValueTask<IOperationDocument?> TryReadAsync(
        OperationDocumentId documentId,
        CancellationToken cancellationToken = default
    ) =>
        documentId.IsEmpty
            ? ValueTask.FromResult<IOperationDocument?>(null)
            : inner.TryReadAsync(
                new OperationDocumentId(_prefix + documentId.Value),
                cancellationToken
            );

    public ValueTask SaveAsync(
        OperationDocumentId documentId,
        IOperationDocument document,
        CancellationToken cancellationToken = default
    ) =>
        inner.SaveAsync(
            new OperationDocumentId(_prefix + documentId.Value),
            document,
            cancellationToken
        );
}
