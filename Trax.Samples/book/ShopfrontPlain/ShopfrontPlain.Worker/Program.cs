using ShopfrontPlain.Checkouts;
using ShopfrontPlain.Fulfilment;
using ShopfrontPlain.Hosting;
using ShopfrontPlain.PlaceOrder;
using ShopfrontPlain.Refunds;
using ShopfrontPlain.Returns;
using ShopfrontPlain.Runs;
using ShopfrontPlain.Scheduling;
using ShopfrontPlain.Suppliers;

var builder = WebApplication.CreateBuilder(args);

var connectionString =
    builder.Configuration.GetConnectionString("Shopfront")
    ?? throw new InvalidOperationException("ConnectionStrings:Shopfront is not set.");
var development = builder.Environment.IsDevelopment();

builder.Services.AddSingleton(development ? RunTimings.Development : RunTimings.Default);
builder.Services.AddShop(connectionString);
builder.Services.AddPlaceOrder();
builder.Services.AddCheckoutRuns();
builder.Services.AddReturnChecks();
builder.Services.AddRefunds();
builder.Services.AddFulfilment();
builder.Services.AddScheduledWork();

// Two loops, so a long packing does not hold up everything else.
builder.Services.AddJobWorker(loops: 2);

// The process is up.
builder.Services.AddHealthChecks();

var app = builder.Build();
app.MapHealthChecks("/health/live");

// Takes this worker's fake supplier down, or brings it back. The restock runs here, so this is
// the supplier it calls.
if (development)
    app.MapPost(
        "/dev/supplier/{state}",
        (string state, FakeSupplier supplier) =>
        {
            supplier.IsDown = string.Equals(state, "down", StringComparison.Ordinal);
            return Results.NoContent();
        }
    );

await app.RunAsync().ConfigureAwait(false);
