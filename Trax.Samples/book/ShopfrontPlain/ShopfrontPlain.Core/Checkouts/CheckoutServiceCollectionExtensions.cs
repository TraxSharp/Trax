using ShopfrontPlain.Hosting;
using ShopfrontPlain.Parcels;

namespace ShopfrontPlain.Checkouts;

public static class CheckoutServiceCollectionExtensions
{
    // What the worker runs for checkouts: their orders, their timers and their parcels'.
    public static IServiceCollection AddCheckoutRuns(this IServiceCollection services) =>
        services
            .AddSingleton<PlaceOrderRunner>()
            .AddSingleton<IJobRunner>(sp => sp.GetRequiredService<PlaceOrderRunner>())
            .AddSingleton<AbandonedCarts>()
            .AddSingleton<IJobRunner>(sp => sp.GetRequiredService<AbandonedCarts>())
            .AddSingleton<ParcelTimers>()
            .AddSingleton<IJobRunner>(sp => sp.GetRequiredService<ParcelTimers>());
}
