using Microsoft.AspNetCore.Mvc.Testing;
using Trax.Core.Extensions;
using Trax.Samples.GraphQLClient.E2E.Factories;

namespace Trax.Samples.GraphQLClient.E2E;

/// <summary>
/// Boots both servers once for the whole suite and builds two clients like the Gateway's, each sending through its server's
/// in-process HttpClient: two servers with different schemas, one client each.
/// </summary>
[SetUpFixture]
public class SharedServerClientsSetup
{
    private static InventoryServerFactory? _inventory;
    private static BillingServerFactory? _billing;
    private static HttpClient? _inventoryHttp;
    private static HttpClient? _billingHttp;

    public static TraxClient Inventory
    {
        get => field.NotNull(nameof(Inventory));
        private set;
    }

    public static TraxClient Billing
    {
        get => field.NotNull(nameof(Billing));
        private set;
    }

    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        _inventory = new InventoryServerFactory();
        _billing = new BillingServerFactory();
        var noRedirects = new WebApplicationFactoryClientOptions { AllowAutoRedirect = false };
        _inventoryHttp = _inventory.CreateClient(noRedirects);
        _billingHttp = _billing.CreateClient(noRedirects);

        Inventory = ClientFor(_inventoryHttp);
        Billing = ClientFor(_billingHttp);
    }

    // The factory's client follows no redirects (AllowAutoRedirect = false above), through a handler the transport
    // cannot inspect, so the options say so.
    private static TraxClient ClientFor(HttpClient http) =>
        new(
            new TraxHttpTransport(
                new TraxHttpTransportOptions
                {
                    Http = http,
                    Endpoint = new Uri("http://localhost/trax/graphql"),
                    HandlerFollowsNoRedirects = true,
                }
            )
        );

    [OneTimeTearDown]
    public async Task OneTimeTearDown()
    {
        _inventoryHttp?.Dispose();
        _billingHttp?.Dispose();
        if (_inventory is not null)
            await _inventory.DisposeAsync().ConfigureAwait(false);
        if (_billing is not null)
            await _billing.DisposeAsync().ConfigureAwait(false);
    }
}
