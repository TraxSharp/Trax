using ShopfrontPlain.Hosting;
using ShopfrontPlain.Restock;
using ShopfrontPlain.Runs;
using ShopfrontPlain.StockReport;
using ShopfrontPlain.Suppliers;

namespace ShopfrontPlain.Scheduling;

public static class SchedulingServiceCollectionExtensions
{
    // What the worker runs for the schedules.
    public static IServiceCollection AddScheduledWork(this IServiceCollection services) =>
        services
            .AddSingleton<FakeSupplier>()
            .AddSingleton<ISupplier>(sp => sp.GetRequiredService<FakeSupplier>())
            .AddScoped<CountStock>()
            .AddScoped<NotifyLowStock>()
            .AddScoped<ReceiveDelivery>()
            .AddSingleton<ScheduledWorkRunner>()
            .AddSingleton<IJobRunner>(sp => sp.GetRequiredService<ScheduledWorkRunner>());

    // What the hub runs for them: the scheduler, and the sweep of runs whose worker died.
    public static IServiceCollection AddScheduler(
        this IServiceCollection services,
        IReadOnlyList<ScheduleDefinition> schedules
    ) =>
        services
            .AddSingleton(schedules)
            .AddSingleton<ScheduleRunner>()
            .AddSingleton<IJobRunner>(sp => sp.GetRequiredService<ScheduleRunner>())
            .AddSingleton<StaleRuns>()
            .AddSingleton<IJobRunner>(sp => sp.GetRequiredService<StaleRuns>());
}
