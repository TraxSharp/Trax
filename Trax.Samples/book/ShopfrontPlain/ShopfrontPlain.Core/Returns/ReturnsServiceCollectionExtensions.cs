using ShopfrontPlain.Hosting;

namespace ShopfrontPlain.Returns;

public static class ReturnsServiceCollectionExtensions
{
    // What runs a return's check: the worker registers it, and the tests with a check of their own.
    public static IServiceCollection AddReturnChecks(this IServiceCollection services) =>
        services
            .AddScoped<IOrderCheck, OrderCheck>()
            .AddSingleton<ReturnCheckRunner>()
            .AddSingleton<IJobRunner>(sp => sp.GetRequiredService<ReturnCheckRunner>());
}
