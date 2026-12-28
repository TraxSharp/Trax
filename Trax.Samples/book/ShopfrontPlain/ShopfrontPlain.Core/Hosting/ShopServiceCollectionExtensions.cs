using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ShopfrontPlain.Auth;
using ShopfrontPlain.Catalogue;
using ShopfrontPlain.Data;
using ShopfrontPlain.Runs;
using ShopfrontPlain.Staff;

namespace ShopfrontPlain.Hosting;

public static class ShopServiceCollectionExtensions
{
    // What the hub and the worker both need: the database, the clock, the catalogue, the record of
    // runs and the staff it tells about failures. The caller is the run's customer, which the
    // worker's runners set; the hub replaces it with the signed-in caller.
    public static IServiceCollection AddShop(
        this IServiceCollection services,
        string connectionString
    )
    {
        services.AddDbContext<ShopDbContext>(options => options.UseNpgsql(connectionString));
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddScoped<RunCaller>();
        services.TryAddScoped<IShopCaller>(sp => sp.GetRequiredService<RunCaller>());
        services.AddScoped<Inventory>();
        services.TryAddSingleton(RunTimings.Default);
        services.AddScoped<RunLog>();
        services.AddSingleton<IStaffNotifier, LoggingStaffNotifier>();
        services.AddSingleton<StaffFailureHook>();
        return services;
    }

    // The loop that runs every registered runner, as a hosted service.
    public static IServiceCollection AddJobWorker(this IServiceCollection services, int loops) =>
        services
            .AddSingleton(sp => ActivatorUtilities.CreateInstance<JobWorker>(sp, loops))
            .AddHostedService(sp => sp.GetRequiredService<JobWorker>());
}
