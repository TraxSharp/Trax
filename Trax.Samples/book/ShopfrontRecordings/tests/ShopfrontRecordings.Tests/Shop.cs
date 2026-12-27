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
// recorder changes is the worker's fake supplier, which it takes down (TakeTheSupplierDown). A
// recording may start the hub alone and the worker later (StartWorker): the hub queues its jobs in
// Postgres, and they wait there until a worker takes them.
internal sealed class Shop : IAsyncDisposable
{
    public const string ConnectionString =
        "Host=localhost;Database=shopfront_recordings;Username=postgres;Password=shopfront";

    private readonly WebApplicationFactory<Program> _hub;
    private WebApplicationFactory<worker::Program>? _worker;

    private Shop(WebApplicationFactory<Program> hub, WebApplicationFactory<worker::Program>? worker)
    {
        _hub = hub;
        _worker = worker;
    }

    public TestServer Hub => _hub.Server;

    // The in-process worker's services, where its fakes are.
    public IServiceProvider WorkerServices =>
        _worker?.Services ?? throw new InvalidOperationException("This shop runs no worker.");

    public static async Task<Shop> Start(bool worker = true)
    {
        await Reset().ConfigureAwait(false);
        var hub = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
            Quiet(host.UseEnvironment("Development"))
                .UseSetting("ConnectionStrings:Shopfront", ConnectionString)
        );
        // The hub first: it migrates, and the worker finds the tables it made.
        _ = hub.Server;
        var shop = new Shop(hub, worker: null);
        if (worker)
            await shop.StartWorker().ConfigureAwait(false);
        return shop;
    }

    public async Task StartWorker()
    {
        if (_worker is not null)
            throw new InvalidOperationException("The worker has started already.");
        var worker = new WebApplicationFactory<worker::Program>().WithWebHostBuilder(host =>
            Quiet(host.UseEnvironment("Development"))
                .UseSetting("ConnectionStrings:Shopfront", ConnectionString)
        );
        _worker = worker;
        await TakeTheSupplierDown(worker).ConfigureAwait(false);
    }

    // The shop restocks every product with three or fewer left from its fake supplier, every
    // minute in Development, on the worker. The recorder takes that supplier down with the worker's
    // own /dev/supplier/down, so the caps the shop has none of stay sold out while the out-of-stock
    // checkout is recorded. Its recording says so.
    private static async Task TakeTheSupplierDown(WebApplicationFactory<worker::Program> worker)
    {
        using var client = worker.CreateClient();
        using var answer = await client
            .PostAsync(new Uri("/dev/supplier/down", UriKind.Relative), content: null)
            .ConfigureAwait(false);
        answer.EnsureSuccessStatusCode();
        if (!worker.Services.GetRequiredService<FakeSupplier>().IsDown)
            throw new InvalidOperationException("The worker's supplier is still up.");
    }

    // The shop's database as staff read it: every product and every order.
    public static ShopfrontDbContext Database() =>
        new(
            new DbContextOptionsBuilder<ShopfrontDbContext>().UseNpgsql(ConnectionString).Options,
            StaffCaller.Instance
        );

    public async ValueTask DisposeAsync()
    {
        if (_worker is not null)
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

    internal static async Task Reset()
    {
        var db = Database();
        await using (db.ConfigureAwait(false))
        {
            await db.Database.EnsureDeletedAsync().ConfigureAwait(false);
            await db.Database.MigrateAsync().ConfigureAwait(false);
        }
    }
}
