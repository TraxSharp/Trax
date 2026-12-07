using System.Globalization;
using Trax.Client;
using Trax.Samples.GraphQLClient.BillingServer;
using Trax.Samples.GraphQLClient.BillingServer.Trains;
using Trax.Samples.GraphQLClient.Gateway;
using Trax.Samples.GraphQLClient.Gateway.Documents;
using Trax.Samples.GraphQLClient.InventoryServer;
using Trax.Samples.GraphQLClient.InventoryServer.Trains;

// One consumer ("server A") talking to two downstream Trax servers with different schemas, through
// two Trax.Client clients: the client names the server, the document names the schema namespace on
// it. This sample starts both servers in-process so it runs with a single `dotnet run`. The clients
// read no schema at run time; their documents were written against each server's schema, and the
// server checks each one it is sent.

const string inventoryUrl = "http://localhost:5310";
const string billingUrl = "http://localhost:5311";

// The composition root names the real clock; the health wait below reads it.
var clock = TimeProvider.System;

var inventory = InventoryServerHost.Build([]);
inventory.Urls.Add(inventoryUrl);
await inventory.StartAsync().ConfigureAwait(false);

var billing = BillingServerHost.Build([]);
billing.Urls.Add(billingUrl);
await billing.StartAsync().ConfigureAwait(false);

// Trax.Client refuses an HttpClient that follows redirects, which could carry a request somewhere
// the caller never named.
using var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false });
await WaitForHealthyAsync(http, $"{inventoryUrl}/trax/health", clock).ConfigureAwait(false);
await WaitForHealthyAsync(http, $"{billingUrl}/trax/health", clock).ConfigureAwait(false);

var inventoryClient = ClientFor(http, new Uri($"{inventoryUrl}/trax/graphql"));
var billingClient = ClientFor(http, new Uri($"{billingUrl}/trax/graphql"));

using var outputs = DemoOutput.Create();
var output = outputs.CreateLogger("demo");

// Every answer is a value: data, the server's errors, or a transport failure. Nothing here throws.
var product = await inventoryClient
    .SendAsync(GatewayDocuments.GetProduct, new ProductVariables(new GetProductInput("SKU-1")))
    .ConfigureAwait(false);
var invoice = await billingClient
    .SendAsync(GatewayDocuments.GetInvoice, new InvoiceVariables(new GetInvoiceInput("INV-1")))
    .ConfigureAwait(false);
if (product.Data is not { } productData || invoice.Data is not { } invoiceData)
{
    output.Fail($"A server did not answer: {product.Message ?? invoice.Message}");
    return 1;
}

var productView = productData.Discover.Inventory.GetProduct;
output.Say(
    string.Create(
        CultureInfo.InvariantCulture,
        $"serverB (inventory) -> {productView.Name}, {productView.QuantityOnHand} on hand"
    )
);
var invoiceView = invoiceData.Discover.Billing.GetInvoice;
output.Say(
    string.Create(
        CultureInfo.InvariantCulture,
        $"serverC (billing)   -> invoice {invoiceView.InvoiceId}: {invoiceView.AmountCents}c ({invoiceView.Status})"
    )
);

// The inventory schema has no billing namespace, so the inventory server refuses a billing
// document with a GraphQL error before it runs anything. The answer says so; it does not throw.
var crossed = await inventoryClient
    .SendAsync(GatewayDocuments.GetInvoice, new InvoiceVariables(new GetInvoiceInput("INV-1")))
    .ConfigureAwait(false);
output.Say(
    crossed.Errors.Count > 0
        ? "serverB refused a billing query (schema isolation holds)"
        : "UNEXPECTED: the inventory server answered a billing query"
);

await inventory.StopAsync().ConfigureAwait(false);
await billing.StopAsync().ConfigureAwait(false);
return crossed.Errors.Count > 0 ? 0 : 1;

// A client for one downstream server: the server is the endpoint it sends to.
static TraxClient ClientFor(HttpClient http, Uri endpoint) =>
    new(new TraxHttpTransport(new TraxHttpTransportOptions { Http = http, Endpoint = endpoint }));

static async Task WaitForHealthyAsync(HttpClient client, string healthUrl, TimeProvider clock)
{
    var deadline = clock.GetUtcNow() + TimeSpan.FromSeconds(30);
    while (clock.GetUtcNow() < deadline)
    {
        try
        {
            var response = await client.GetAsync(healthUrl).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
                return;
        }
        catch (HttpRequestException)
        {
            // server not up yet
        }

        await Task.Delay(TimeSpan.FromMilliseconds(100), clock).ConfigureAwait(false);
    }

    throw new TimeoutException($"Server at {healthUrl} did not become healthy within 30s.");
}
