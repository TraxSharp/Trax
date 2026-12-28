using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Trax.Effect.Data.Postgres.Services.DomainContext;

/// <summary>
/// What <c>dotnet ef</c> builds a PostgreSQL domain context from, instead of starting the host.
/// Derive a class from it, with no body, in the project that holds the context.
/// </summary>
/// <typeparam name="TContext">
/// The context. It needs a public constructor that takes only its options: the tools build it from
/// those, with no services, so a context that reads the caller sees no one's rows.
/// </typeparam>
/// <remarks>
/// It builds the model offline: <c>dotnet ef migrations add</c> connects to nothing. The
/// connection string is a placeholder for a local server, which
/// <c>dotnet ef database update --connection</c> replaces. The migrations history table goes in
/// the context's own schema, as it does for the host (see <c>DomainDataContext</c>).
/// </remarks>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/configuration/domain-data-context-design-time-factory">SDK reference</seealso>
public abstract class DomainDataContextDesignTimeFactory<TContext>
    : IDesignTimeDbContextFactory<TContext>
    where TContext : DbContext
{
    /// <summary>The connection string the context is built with: a local server, never reached offline.</summary>
    public const string PlaceholderConnectionString = "Host=localhost";

    /// <summary>Builds the context from Npgsql options alone.</summary>
    /// <param name="args">The arguments passed to the tools after <c>--</c>; not read.</param>
    /// <returns>The context.</returns>
    /// <exception cref="InvalidOperationException">
    /// <typeparamref name="TContext"/> has no public constructor that takes only its options.
    /// </exception>
    public TContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<TContext>()
            .UseNpgsql(PlaceholderConnectionString)
            .Options;
        if (typeof(TContext).GetConstructor([typeof(DbContextOptions<TContext>)]) is not { } build)
            throw new InvalidOperationException(
                $"{typeof(TContext).Name} has no public constructor that takes only "
                    + $"DbContextOptions<{typeof(TContext).Name}>, which the EF tools build it from. "
                    + "Add one that passes a caller who sees nothing."
            );
        return (TContext)build.Invoke([options]);
    }
}
