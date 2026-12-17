using Shopfront;
using Shopfront.Extensions;
using Shopfront.Staff;
using Shopfront.Suppliers;
using Trax.Api.Auth;
using Trax.Effect.Broadcaster.RabbitMQ.Extensions;
using Trax.Effect.Data.Extensions;
using Trax.Effect.Data.Postgres.Extensions;
using Trax.Effect.Extensions;
using Trax.Effect.JunctionProvider.Logging.Extensions;
using Trax.Effect.JunctionProvider.Progress.Extensions;
using Trax.Effect.Provider.Parameter.Extensions;
using Trax.Mediator.Extensions;
using Trax.Scheduler.Extensions;

var builder = WebApplication.CreateBuilder(args);

var connectionString =
    builder.Configuration.GetConnectionString("Shopfront")
    ?? throw new InvalidOperationException("ConnectionStrings:Shopfront is not set.");

// The key the hub and the workers sign their events with. A process drops any event not signed
// with it. appsettings.Development.json holds a key printed in the book, for Development only.
var broadcastKey = Convert.FromBase64String(
    builder.Configuration["Broadcast:SigningKey"]
        ?? throw new InvalidOperationException("Broadcast:SigningKey is not set.")
);

builder.Services.AddShopfront(connectionString);

// The trains ask who the caller is. On the worker nobody is, and that is the answer they get.
builder.Services.AddTraxPrincipalAccessor();

builder.Services.AddTrax(trax =>
    trax.AddEffects(effects =>
            effects
                .UsePostgres(connectionString)
                // The runs this worker executes reach the hub's subscriptions over RabbitMQ, read
                // from configuration as the hub reads it.
                .UseBroadcaster(broadcaster =>
                    broadcaster.UseRabbitMq(
                        builder.Configuration,
                        rabbit =>
                        {
                            rabbit.SigningKey = broadcastKey;
                            // As on the hub: plain amqp:// only where the deployment says so.
                            rabbit.AllowInsecureTransport = string.Equals(
                                builder.Configuration["Broadcast:AllowInsecureTransport"],
                                "true",
                                StringComparison.OrdinalIgnoreCase
                            );
                        }
                    )
                )
                .SaveTrainParameters()
                .AddJunctionLogger(serializeJunctionData: true)
                .AddJunctionProgress()
                .AddDecisionRecording()
                .AddJunctionEvents()
                .AddLifecycleHook<StaffFailureHook>()
        )
        .AddMediator(mediator =>
            mediator
                .ScanAssemblies(typeof(ManifestNames).Assembly)
                // The hub authorized every job this worker runs before it was queued.
                .AllowMissingAuthorizationService()
        )
);
builder.Services.AddTraxWorker(worker => worker.WorkerCount = 2);

// The process is up. Trax has no check of its own for a worker.
builder.Services.AddHealthChecks();

var app = builder.Build();
app.MapHealthChecks("/health/live");

// Takes this process's fake supplier down, or brings it back. The restock runs here, so its
// supplier is this process's, and the switch has to be here too.
if (app.Environment.IsDevelopment())
{
    app.MapPost(
        "/dev/supplier/{state}",
        (string state, FakeSupplier supplier) =>
        {
            supplier.IsDown = string.Equals(state, "down", StringComparison.Ordinal);
            return Results.NoContent();
        }
    );
}

// Serves; or reports what the worker needs from its deployment (--trax-export-deploy) and exits.
await app.RunTraxAsync(args).ConfigureAwait(false);
