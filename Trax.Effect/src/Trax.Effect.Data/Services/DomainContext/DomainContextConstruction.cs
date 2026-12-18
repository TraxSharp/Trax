using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Trax.Effect.Data.Services.DomainContext;

/// <summary>
/// How a domain context is built: whether it may be pooled, and where its EF migrations history
/// table goes.
/// </summary>
internal static class DomainContextConstruction
{
    /// <summary>
    /// Whether any public constructor of <paramref name="context"/> takes something other than its
    /// options. Such a context reads services of the scope that builds it, so it is never pooled.
    /// </summary>
    internal static bool TakesServices(Type context) =>
        context
            .GetConstructors(BindingFlags.Public | BindingFlags.Instance)
            .Any(constructor =>
                constructor
                    .GetParameters()
                    .Any(parameter =>
                        !typeof(DbContextOptions).IsAssignableFrom(parameter.ParameterType)
                    )
            );

    /// <summary>
    /// On Npgsql, names <paramref name="schema"/> as the migrations history table's schema when the
    /// options name none. Any other provider, or options that already name one, are left alone.
    /// </summary>
    internal static void PlaceMigrationsHistory(DbContextOptionsBuilder builder, string schema)
    {
        if (UnplacedNpgsqlHistory(builder) is not { } relational)
            return;
        ((IDbContextOptionsBuilderInfrastructure)builder).AddOrUpdateExtension(
            relational.WithMigrationsHistoryTableSchema(schema)
        );
    }

    /// <summary>
    /// <see cref="PlaceMigrationsHistory(DbContextOptionsBuilder, string)"/> for a pooled
    /// <typeparamref name="TContext"/>, whose options are frozen before its own
    /// <c>OnConfiguring</c> runs, when the context opts in. The schema is read from a context built
    /// from these options and left unused: one whose services were never built holds nothing to
    /// dispose.
    /// </summary>
    internal static void PlaceMigrationsHistory<TContext>(DbContextOptionsBuilder builder)
        where TContext : DbContext
    {
        if (
            !typeof(ISchemaOwner).IsAssignableFrom(typeof(TContext))
            || UnplacedNpgsqlHistory(builder) is null
        )
            return;

        var probe = (DbContext?)Activator.CreateInstance(typeof(TContext), builder.Options);
        if (probe is ISchemaOwner { MigrationsHistorySchema: { } schema })
            PlaceMigrationsHistory(builder, schema);
    }

    // Npgsql's options extension, found by name so this package takes no dependency on it.
    private static RelationalOptionsExtension? UnplacedNpgsqlHistory(
        DbContextOptionsBuilder builder
    )
    {
        var relational = builder
            .Options.Extensions.OfType<RelationalOptionsExtension>()
            .FirstOrDefault();
        return
            relational is { MigrationsHistoryTableSchema: null }
            && relational.GetType().FullName is { } name
            && name.Contains("Npgsql", StringComparison.Ordinal)
            ? relational
            : null;
    }
}
