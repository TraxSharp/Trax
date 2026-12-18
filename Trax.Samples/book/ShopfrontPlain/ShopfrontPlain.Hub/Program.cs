using Microsoft.Extensions.DependencyInjection.Extensions;
using ShopfrontPlain.Auth;
using ShopfrontPlain.Catalogue;
using ShopfrontPlain.Checkouts;
using ShopfrontPlain.Data;
using ShopfrontPlain.Hosting;
using ShopfrontPlain.Orders;
using ShopfrontPlain.PlaceOrder;
using ShopfrontPlain.Returns;
using ShopfrontPlain.Runs;
using ShopfrontPlain.Scheduling;

var builder = WebApplication.CreateBuilder(args);

var connectionString =
    builder.Configuration.GetConnectionString("Shopfront")
    ?? throw new InvalidOperationException("ConnectionStrings:Shopfront is not set.");
var development = builder.Environment.IsDevelopment();

builder.Services.AddSingleton(development ? RunTimings.Development : RunTimings.Default);
builder.Services.AddShop(connectionString);
builder.Services.AddPlaceOrder();

// The hub runs the schedules and gives up on runs whose worker died; the worker runs the work.
var schedules = ShopSchedules.All(development);
builder.Services.AddScheduler(schedules);
builder.Services.AddJobWorker(loops: 1);

// Here the caller is whoever signed the request in.
builder.Services.AddHttpContextAccessor();
builder.Services.Replace(ServiceDescriptor.Scoped<IShopCaller, HttpShopCaller>());
builder.Services.AddShopAuth(builder.Configuration, development);
builder.Services.AddAuthorization();

// The storefront is served from another origin, which the browser asks the hub to allow.
builder.Services.AddCors(cors =>
    cors.AddDefaultPolicy(policy =>
        policy
            .WithOrigins(
                builder.Configuration["Storefront:Origin"]
                    ?? throw new InvalidOperationException("Storefront:Origin is not set.")
            )
            .AllowAnyHeader()
            .AllowAnyMethod()
    )
);

// Live while the scheduler's loop comes round; ready when the database answers.
builder
    .Services.AddHealthChecks()
    .AddCheck<JobWorkerLiveness>("scheduler", tags: ["live"])
    .AddCheck<DatabaseHealthCheck>("database", tags: ["ready"]);

// Only the registered requests run. PersistedOperations:Require=false lets anything through, for
// exploring by hand, and is read in Development only: anywhere else the setting is ignored.
var requirePersisted =
    !development
    || builder.Configuration.GetValue("PersistedOperations:Require", defaultValue: true);

var app = builder.Build();

// In Development the hub brings the schema up to date before it serves. Deployed, the deploy runs
// the hub once with --migrate before any process of the new version starts. Then it writes the
// declared schedules, on every start.
var migrateOnly = args.Contains("--migrate", StringComparer.Ordinal);
var startup = app.Services.CreateAsyncScope();
await using (startup.ConfigureAwait(false))
{
    var db = startup.ServiceProvider.GetRequiredService<ShopDbContext>();
    if (development || migrateOnly)
        await ShopDatabase.MigrateAsync(db, CancellationToken.None).ConfigureAwait(false);
    if (migrateOnly)
        return;
    var clock = startup.ServiceProvider.GetRequiredService<TimeProvider>();
    await ScheduleRunner
        .Sync(db, schedules, clock.GetUtcNow().UtcDateTime, CancellationToken.None)
        .ConfigureAwait(false);
}

app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UsePersistedOperations(requirePersisted, app.Logger);

app.MapCatalogue();
app.MapOrders();
app.MapRuns();
app.MapRunOperations();
app.MapScheduling();
app.MapCheckouts();
app.MapReturns();
app.MapStaffReturns();
app.MapSupportReturns();

app.MapHealthChecks("/health/live", new() { Predicate = check => check.Tags.Contains("live") })
    .AllowAnonymous();
app.MapHealthChecks("/health/ready", new() { Predicate = check => check.Tags.Contains("ready") })
    .AllowAnonymous();

if (development)
    app.MapGet(
            "/dev/token/{user}",
            (string user, TimeProvider clock, bool staff = false) =>
                DevJwt.Mint(user, staff ? Roles.Staff : Roles.Customer, clock)
        )
        .AllowAnonymous();

await app.RunAsync().ConfigureAwait(false);
