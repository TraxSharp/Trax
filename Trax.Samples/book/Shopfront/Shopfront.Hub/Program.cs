using Shopfront;
using Shopfront.Auth;
using Shopfront.Data;
using Shopfront.Extensions;
using Shopfront.Staff;
using Shopfront.Trains.LowStockCheck;
using Shopfront.Trains.Restock;
using Shopfront.Trains.StockReport;
using Trax.Api.Auth.Jwt;
using Trax.Api.Dashboard.Extensions;
using Trax.Api.Extensions;
using Trax.Api.GraphQL.Extensions;
using Trax.Api.GraphQL.PersistedOperations.Extensions;
using Trax.Effect.Broadcaster.RabbitMQ.Extensions;
using Trax.Effect.Data.Extensions;
using Trax.Effect.Data.Postgres.Extensions;
using Trax.Effect.Enums;
using Trax.Effect.Extensions;
using Trax.Effect.JunctionProvider.Progress.Extensions;
using Trax.Effect.Models.Manifest;
using Trax.Mediator.Extensions;
using Trax.Scheduler.Extensions;
using Trax.Scheduler.Services.Scheduling;
using Trax.StateMachine.Persistence;

var builder = WebApplication.CreateBuilder(args);

var connectionString =
    builder.Configuration.GetConnectionString("Shopfront")
    ?? throw new InvalidOperationException("ConnectionStrings:Shopfront is not set.");

builder.Services.AddShopfront(connectionString);

// Tokens from Auth:Authority for Auth:Audience; in Development, from the hub's own /dev/token.
builder.Services.AddTraxJwtAuth(builder.Configuration, builder.Environment);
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

builder.Services.AddTrax(trax =>
    trax.AddEffects(effects =>
            effects
                .UsePostgres(connectionString)
                // A deploy's migrate step brings the shop's schema up to date; in Development the
                // hub does it before it serves.
                .Migrate<ShopfrontDbContext>(atStartInDevelopment: true)
                // What the worker runs reaches the hub's subscriptions, and the other way round:
                // the broker and the key every process signs its events with, from RabbitMq:*.
                .UseBroadcaster(broadcaster => broadcaster.UseRabbitMq(builder.Configuration))
                .RecordRuns(junctionData: true)
                .AddLifecycleHook<StaffFailureHook>()
        )
        // Checkout and the parcel are classes in the library. Returns are derived from
        // features/ by trax machine from-gherkin, which writes machines/from-features; the
        // build copies it to machines/ beside the hub.
        .AddStateMachines(
            machines => machines.ServeFeatures("machines", typeof(ManifestNames).Assembly),
            typeof(ManifestNames).Assembly
        )
        .AddMediator(typeof(ManifestNames).Assembly)
        .AddScheduler(scheduler =>
            // The hub hands every job to the worker through Postgres and runs none itself. In
            // Development, retries come seconds apart and a dead worker's run is given up on
            // after a minute, to be watched.
            scheduler
                .QueueForWorkers()
                .FastInDevelopment()
                .Schedule<IStockReportTrain>(
                    ManifestNames.StockReport,
                    new StockReportInput(),
                    Cron.Daily(hour: 2),
                    options =>
                        options
                            // The shop's holidays: no count, and none the morning after.
                            .Exclude(
                                Exclude.Dates(new DateOnly(2026, 12, 25), new DateOnly(2027, 1, 1))
                            )
                            .OnMisfire(MisfirePolicy.DoNothing)
                            .Variance(TimeSpan.FromMinutes(10))
                )
                .ThenInclude<ILowStockCheckTrain>(
                    ManifestNames.LowStockCheck,
                    new LowStockCheckInput { Threshold = 3 }
                )
                .Schedule<IRestockTrain>(
                    ManifestNames.Restock,
                    new RestockInput { Threshold = 3 },
                    builder.Environment.IsDevelopment() ? Every.Minutes(1) : Every.Hours(1),
                    options => options.MaxRetries(2)
                )
        )
);

builder.Services.AddTraxGraphQL(graphql =>
    graphql
        .AddDbContext<ShopfrontDbContext>()
        .ExposeOperationQueries()
        .ExposeOperationMutations()
        .GateOperations(roles: Roles.Staff)
        .UsePersistedOperations(persisted =>
            persisted
                .SingleNode()
                // Only registered documents run, and introspection with them. In Development,
                // PersistedOperations:Require=false lets text run too, for tests and exploring.
                .RequirePersistedOutsideDevelopment(builder.Environment, builder.Configuration)
                // The storefront's documents, which trax client writes and the build copies here.
                .ClientDocuments(Path.Combine(AppContext.BaseDirectory, "trax.documents.json"))
        )
);

// Liveness: the scheduler is still dispatching. Readiness: the database answers, and how the
// runs are going.
builder.Services.AddTraxHealthChecks().AddTraxHealthCheck(tags: "ready");

var app = builder.Build();

app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseTraxGraphQL();
app.UseTraxApiDashboard(dashboard => dashboard.AllowAnonymousShell());
app.MapTraxHealthChecks();
app.MapTraxDevTokens();

// Serves; or writes the client manifest (--trax-export-client), reports what the hub needs from
// its deployment (--trax-export-deploy), migrates (--trax-migrate), or drains and resumes the
// hosts (--trax-drain, --trax-resume), and exits.
await app.RunTraxAsync(args).ConfigureAwait(false);
