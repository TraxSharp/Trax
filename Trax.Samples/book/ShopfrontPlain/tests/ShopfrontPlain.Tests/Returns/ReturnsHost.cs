using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using ShopfrontPlain.Auth;
using ShopfrontPlain.Hosting;
using ShopfrontPlain.Returns;

namespace ShopfrontPlain.Tests.Returns;

// The hub, started once for the feature, and beside it the worker's side: the runner the worker
// process loops on, here with a check each scenario answers.
internal static class ReturnsHost
{
    private static WebApplicationFactory<Program>? hub;
    private static ServiceProvider? worker;

    public static FakeOrderCheck Check { get; } = new();

    public static FakeRefundScheduler Refunds { get; } = new();

    public static async Task Start()
    {
        await TestDatabase.Reset(TestDatabase.Features).ConfigureAwait(false);
        hub = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
            host.UseEnvironment("Development")
                .UseSetting("ConnectionStrings:Shopfront", TestDatabase.Features)
        );
        worker = new ServiceCollection()
            .AddLogging()
            .AddShop(TestDatabase.Features)
            .AddReturnChecks()
            .AddSingleton<IOrderCheck>(Check)
            .AddSingleton<IRefundScheduler>(Refunds)
            .BuildServiceProvider();
    }

    public static async Task Stop()
    {
        if (hub is not null)
            await hub.DisposeAsync().ConfigureAwait(false);
        if (worker is not null)
            await worker.DisposeAsync().ConfigureAwait(false);
    }

    // A client signed in as this user, with a token the hub accepts in Development.
    public static HttpClient ClientFor(string user, string role)
    {
        var client = Started(hub).CreateClient();
        client.DefaultRequestHeaders.Authorization = new(
            "Bearer",
            DevJwt.Mint(user, role, TimeProvider.System)
        );
        return client;
    }

    // Runs every queued check, as the worker process would.
    public static async Task RunChecks()
    {
        var runner = Started(worker).GetRequiredService<ReturnCheckRunner>();
        while (await runner.RunOnceAsync(CancellationToken.None).ConfigureAwait(false)) { }
    }

    // Runs every return staff accepted, as the worker process would.
    public static async Task RunApprovals()
    {
        var runner = Started(worker).GetRequiredService<ReturnApprovalRunner>();
        while (await runner.RunOnceAsync(CancellationToken.None).ConfigureAwait(false)) { }
    }

    private static T Started<T>(T? started)
        where T : class =>
        started ?? throw new InvalidOperationException("The hub is not started.");
}
