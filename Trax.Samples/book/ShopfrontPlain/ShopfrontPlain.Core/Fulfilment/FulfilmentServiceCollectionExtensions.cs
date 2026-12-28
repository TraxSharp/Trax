using ShopfrontPlain.Couriers;
using ShopfrontPlain.Hosting;
using ShopfrontPlain.Warehouse;

namespace ShopfrontPlain.Fulfilment;

public static class FulfilmentServiceCollectionExtensions
{
    // What the worker runs to fulfil an order.
    public static IServiceCollection AddFulfilment(this IServiceCollection services) =>
        services
            .AddSingleton<ICourier, FakeCourier>()
            .AddSingleton<IWarehouse, FakeWarehouse>()
            .AddScoped<BuyLabel>()
            .AddScoped<PackOrder>()
            .AddSingleton<FulfilOrderRunner>()
            .AddSingleton<IJobRunner>(sp => sp.GetRequiredService<FulfilOrderRunner>());
}
