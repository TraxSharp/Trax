---
title: "10.5 Schedule it, with retries"
description: "Chapter 10 of the Trax book, section 5: Schedule it, with retries."
type: tutorial
area: general
parent: "10. Failures, retries and dead letters"
grand_parent: The Trax book
nav_order: 5
snippet_context: none
follows: book/failures-retries-and-dead-letters/tell-staff-when-scheduled-work-fails
---

# 10.5 Schedule it, with retries

`ManifestNames.cs`:

```csharp compile=app file=ManifestNames.cs
namespace Shopfront;

// The external id of each manifest Shopfront schedules: its identity on every start and every host.
public static class ManifestNames
{
    public const string StockReport = "stock-report";
    public const string LowStockCheck = "low-stock-check";
    public const string Restock = "restock";
}
```

`Program.cs`:

```csharp compile=app file=Program.cs
using Shopfront;
using Shopfront.Auth;
using Shopfront.Data;
using Shopfront.Extensions;
using Shopfront.Staff;
using Shopfront.Suppliers;
using Shopfront.Trains.LowStockCheck;
using Shopfront.Trains.Restock;
using Shopfront.Trains.StockReport;
using Trax.Api.Auth.Jwt;
using Trax.Api.Dashboard.Extensions;
using Trax.Api.GraphQL.Extensions;
using Trax.Effect.Data.Extensions;
using Trax.Effect.Data.Postgres.Extensions;
using Trax.Effect.Data.Services.DomainContext;
using Trax.Effect.Enums;
using Trax.Effect.Extensions;
using Trax.Effect.JunctionProvider.Progress.Extensions;
using Trax.Effect.Models.Manifest;
using Trax.Mediator.Extensions;
using Trax.Scheduler.Extensions;
using Trax.Scheduler.Services.Scheduling;

var builder = WebApplication.CreateBuilder(args);

var connectionString =
    builder.Configuration.GetConnectionString("Shopfront")
    ?? throw new InvalidOperationException("ConnectionStrings:Shopfront is not set.");

builder.Services.AddShopfront(connectionString);

// Tokens from Auth:Authority for Auth:Audience; in Development, from the hub's own /dev/token.
builder.Services.AddTraxJwtAuth(builder.Configuration, builder.Environment);
builder.Services.AddAuthorization();

builder.Services.AddTrax(trax =>
    trax.AddEffects(effects =>
            effects
                .UsePostgres(connectionString)
                .RecordRuns(junctionData: true)
                .AddLifecycleHook<StaffFailureHook>()
        )
        .AddMediator(typeof(Program).Assembly)
        .AddScheduler(scheduler =>
            // In Development, retries come seconds apart rather than minutes, to be watched.
            scheduler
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
);

var app = builder.Build();

await app.Services.EnsureSchemaCreatedAsync<ShopfrontDbContext>();

app.UseAuthentication();
app.UseAuthorization();
app.UseTraxGraphQL();
app.UseTraxApiDashboard(dashboard => dashboard.AllowAnonymousShell());
app.MapTraxDevTokens();

// Takes the fake supplier down, or brings it back.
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

await app.RunAsync();
```

What is new:

- **`MaxRetries(2)`** retries a failed restock twice, so it runs at most three times. The third
  failure makes it a dead letter.
- **The backoff** spaces the retries out. The first waits `DefaultRetryDelay`, five minutes by
  default, and each one after it waits twice as long as the last, up to `MaxRetryDelay`, an hour by
  default. These are the scheduler's settings, shared by every manifest. **`FastInDevelopment()`**
  makes them five seconds and thirty in Development only, so the whole story takes less than a
  minute; anywhere else it changes nothing.
- **`AddLifecycleHook<StaffFailureHook>()`** registers the hook. It goes last in `AddEffects`,
  after the effects that need the data provider before them.
- **The restock runs every hour**, and every minute in Development.
- **`/dev/supplier/{state}`** flips the fake supplier, in Development only.

## SDK Reference

> [Schedule](/docs/sdk-reference/scheduler-api/schedule) | [AddScheduler](/docs/sdk-reference/scheduler-api/add-scheduler) | [How retries work](/docs/scheduler/how-retries-work) | [Resolve a dead letter](/docs/scheduler/dead-letters-and-cleanup) | [AddLifecycleHook](/docs/sdk-reference/configuration/add-lifecycle-hook)

---

Next: [10.6 Watch it fail](/docs/book/failures-retries-and-dead-letters/watch-it-fail)
