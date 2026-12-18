using ShopfrontPlain.Hosting;

namespace ShopfrontPlain.Returns;

public static class ReturnsServiceCollectionExtensions
{
    // What runs a return's check, and the refund of one staff accepted: the worker registers them,
    // and the tests with a check and a refund scheduling of their own.
    public static IServiceCollection AddReturnChecks(this IServiceCollection services) =>
        services
            .AddScoped<IOrderCheck, OrderCheck>()
            .AddSingleton<ReturnCheckRunner>()
            .AddSingleton<IJobRunner>(sp => sp.GetRequiredService<ReturnCheckRunner>())
            .AddScoped<IRefundScheduler, RefundScheduler>()
            .AddSingleton<ReturnApprovalRunner>()
            .AddSingleton<IJobRunner>(sp => sp.GetRequiredService<ReturnApprovalRunner>());
}
