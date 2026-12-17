extern alias worker;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shopfront.Data;
using Shopfront.Suppliers;

namespace ShopfrontRecordings;

// The shop as it runs: the hub, which serves the storefront and holds every checkout, and a worker,
// which runs the workflows the hub queues. Both are the shop's own Program, in Development, on the
// suite's Postgres and RabbitMQ and a database of their own, new for each run. The one thing the
// recorder changes is the worker's fake supplier, which it keeps down (KeepTheSupplierDown).
internal sealed class Shop : IAsyncDisposable
{
    public const string ConnectionString =
        "Host=localhost;Database=shopfront_recordings;Username=postgres;Password=shopfront";

    private readonly WebApplicationFactory<Program> _hub;
    private readonly WebApplicationFactory<worker::Program> _worker;

    private Shop(WebApplicationFactory<Program> hub, WebApplicationFactory<worker::Program> worker)
    {
        _hub = hub;
        _worker = worker;
    }

    public TestServer Hub => _hub.Server;

    public static async Task<Shop> Start()
    {
        await Reset().ConfigureAwait(false);
        var hub = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
            Quiet(host.UseEnvironment("Development"))
                .UseSetting("ConnectionStrings:Shopfront", ConnectionString)
        );
        // The hub first: it migrates, and the worker finds the tables it made.
        _ = hub.Server;
        var worker = new WebApplicationFactory<worker::Program>().WithWebHostBuilder(host =>
            Quiet(host.UseEnvironment("Development"))
                .UseSetting("ConnectionStrings:Shopfront", ConnectionString)
        );
        _ = worker.Server;
        KeepTheSupplierDown(worker.Services);
        return new Shop(hub, worker);
    }

    // The shop restocks every product with three or fewer left from its fake supplier, every
    // minute in Development, on the worker. The recorder takes that supplier down, as the hub's own
    // /dev/supplier/down does for the hub's, so the caps the shop has none of stay sold out while
    // the out-of-stock checkout is recorded. Its recording says so.
    private static void KeepTheSupplierDown(IServiceProvider worker) =>
        worker.GetRequiredService<FakeSupplier>().IsDown = true;

    // The shop's database as staff read it: every product and every order.
    public static ShopfrontDbContext Database() =>
        new(
            new DbContextOptionsBuilder<ShopfrontDbContext>()
                .UseNpgsql(ConnectionString, ShopfrontDatabase.Npgsql)
                .Options,
            StaffCaller.Instance
        );

    public async ValueTask DisposeAsync()
    {
        await _worker.DisposeAsync().ConfigureAwait(false);
        await _hub.DisposeAsync().ConfigureAwait(false);
    }

    // Warnings and errors only: the shop logs every step's data in Development.
    private static IWebHostBuilder Quiet(IWebHostBuilder host) =>
        host.UseSetting("Logging:LogLevel:Default", "Warning")
            .UseSetting("Logging:LogLevel:Microsoft.AspNetCore", "Warning")
            .UseSetting(
                "Logging:LogLevel:Trax.Effect.JunctionProvider.Logging.Services.JunctionLoggerProvider.JunctionLoggerProvider",
                "Warning"
            );

    private static async Task Reset()
    {
        var db = Database();
        await using (db.ConfigureAwait(false))
        {
            await db.Database.EnsureDeletedAsync().ConfigureAwait(false);
            await db.Database.MigrateAsync().ConfigureAwait(false);
        }
    }
}
