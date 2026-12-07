using HotChocolate.Execution.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Trax.Api.GraphQL.Hardening;

namespace Trax.Api.GraphQL.Configuration.TraxGraphQLBuilder;

public partial class TraxGraphQLBuilder
{
    /// <summary>The schemas Trax builds beside the trax schema, in the order they were added.</summary>
    internal List<TraxBuiltSchema> BuiltSchemas { get; } = [];

    /// <summary>
    /// What a feature package adds to every schema Trax builds, the trax schema included, such as
    /// persisted operations' storage and request middleware.
    /// </summary>
    internal List<Action<IRequestExecutorBuilder>> EverySchemaConfigurations { get; } = [];

    /// <summary>
    /// Adds a schema Trax builds and serves at <paramref name="path"/> beside the trax schema,
    /// under the trax schema's protections as <paramref name="protect"/> changes them.
    /// </summary>
    internal TraxGraphQLBuilder AddBuiltSchema(
        string name,
        string path,
        Action<IServiceCollection, IRequestExecutorBuilder> describe,
        Func<SchemaProtections, SchemaProtections>? protect = null
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(describe);

        if (string.Equals(name, TraxSchemaHardening.TraxSchemaName, StringComparison.Ordinal))
            throw new ArgumentException(
                $"The schema name '{name}' is the trax schema's. Give the schema another name.",
                nameof(name)
            );
        if (BuiltSchemas.Exists(s => string.Equals(s.Name, name, StringComparison.Ordinal)))
            throw new ArgumentException($"A schema named '{name}' is already added.", nameof(name));
        if (
            BuiltSchemas.Exists(s =>
                string.Equals(
                    s.Path.TrimEnd('/'),
                    path.TrimEnd('/'),
                    StringComparison.OrdinalIgnoreCase
                )
            )
        )
            throw new ArgumentException($"A schema is already served at '{path}'.", nameof(path));

        BuiltSchemas.Add(new TraxBuiltSchema(name, path, protect ?? (p => p), describe));
        return this;
    }

    /// <summary>
    /// Runs <paramref name="configure"/> on every schema Trax builds, the trax schema and each one
    /// added beside it.
    /// </summary>
    internal TraxGraphQLBuilder ConfigureEverySchema(Action<IRequestExecutorBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        EverySchemaConfigurations.Add(configure);
        return this;
    }
}
