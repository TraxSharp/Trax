using ShopfrontPlain.Fraud;
using ShopfrontPlain.Payments;

namespace ShopfrontPlain.PlaceOrder;

public static class PlaceOrderServiceCollectionExtensions
{
    // What placing an order needs, in the hub, which places orders on request, and in the worker,
    // which places a checkout's.
    public static IServiceCollection AddPlaceOrder(this IServiceCollection services) =>
        services
            .AddScoped<PriceCart>()
            .AddScoped<AssessRisk>()
            .AddScoped<FraudCheck>()
            .AddScoped<ReserveStock>()
            .AddScoped<TakePayment>()
            .AddScoped<ConfirmOrder>()
            .AddScoped<PlaceOrderService>()
            .AddSingleton<FakePaymentProvider>()
            .AddSingleton<IPaymentProvider>(sp => sp.GetRequiredService<FakePaymentProvider>())
            .AddSingleton(FraudRules.Live())
            .AddSingleton<ICandidateFraudDecider, StricterFraudRules>();
}
