using Microsoft.Extensions.DependencyInjection.Extensions;
using ShopfrontPlain.Hosting;
using ShopfrontPlain.Mail;
using ShopfrontPlain.Payments;

namespace ShopfrontPlain.Refunds;

public static class RefundsServiceCollectionExtensions
{
    // What the worker runs to refund an accepted return.
    public static IServiceCollection AddRefunds(this IServiceCollection services)
    {
        services.TryAddSingleton<FakePaymentProvider>();
        return services
            .AddSingleton<IRefundProvider>(sp => sp.GetRequiredService<FakePaymentProvider>())
            .AddSingleton<IReturnReader, ReturnReader>()
            .AddSingleton<FakeCustomerMailer>()
            .AddSingleton<ICustomerMailer>(sp => sp.GetRequiredService<FakeCustomerMailer>())
            .AddSingleton<RefundRunner>()
            .AddSingleton<IJobRunner>(sp => sp.GetRequiredService<RefundRunner>());
    }
}
