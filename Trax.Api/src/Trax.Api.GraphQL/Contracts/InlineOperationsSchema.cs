namespace Trax.Api.GraphQL.Contracts;

/// <summary>
/// A contract schema that accepts inline documents on a host that requires persisted operations,
/// registered once per contract that calls <see cref="ContractSchemaBuilder.AllowInlineOperations"/>.
/// Persisted-operation enforcement reads every registration and lets that schema's inline documents
/// through; the trax schema and every other contract keep the host's rule.
/// </summary>
/// <param name="Name">The schema's name.</param>
internal sealed record InlineOperationsSchema(string Name);
