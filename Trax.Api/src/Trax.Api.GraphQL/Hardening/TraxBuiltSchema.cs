using HotChocolate.Execution.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Trax.Api.GraphQL.Hardening;

/// <summary>
/// A schema Trax builds beside the trax schema and serves at its own path, under the same
/// protections: a contract schema, today.
/// </summary>
/// <param name="Name">The HotChocolate schema name, unique in the host.</param>
/// <param name="Path">The route it is served at.</param>
/// <param name="Protect">
/// Its protections, from the trax schema's: the identity when the schema overrides none.
/// </param>
/// <param name="Describe">Adds the schema's document, resolvers and services.</param>
internal sealed record TraxBuiltSchema(
    string Name,
    string Path,
    Func<SchemaProtections, SchemaProtections> Protect,
    Action<IServiceCollection, IRequestExecutorBuilder> Describe
);
