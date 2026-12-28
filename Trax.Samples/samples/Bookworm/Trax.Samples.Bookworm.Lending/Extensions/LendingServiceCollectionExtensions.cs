using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Trax.Effect.Data.Services.DomainContext;
using Trax.Samples.Bookworm.Lending.Context;

namespace Trax.Samples.Bookworm.Lending.Extensions;

/// <summary>Registration for the lending data context.</summary>
public static class LendingServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="LendingDbContext"/> behind <see cref="ILendingDbContext"/> against
    /// PostgreSQL, with <typeparamref name="TCaller"/> as the caller its owner-scope filters read.
    /// </summary>
    /// <remarks>
    /// The context takes the caller, so <c>AddDomainDataContext</c> does not pool it: it registers
    /// a scoped factory, which builds each context with the scoped <see cref="ILendingCaller"/> of
    /// the request resolving it. The GraphQL query models resolve <see cref="LendingDbContext"/>
    /// from the request scope too, so they read through the same filters.
    /// </remarks>
    public static IServiceCollection AddLendingDataContext<TCaller>(
        this IServiceCollection services,
        string connectionString
    )
        where TCaller : class, ILendingCaller
    {
        services.AddScoped<ILendingCaller, TCaller>();
        return services.AddDomainDataContext<ILendingDbContext, LendingDbContext>(options =>
            options.UseNpgsql(connectionString)
        );
    }
}
