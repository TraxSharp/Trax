---
title: "16.4 Schedule it"
description: "Chapter 16 of the Trax book, section 4: Schedule it."
type: tutorial
area: general
parent: "16. Refunding a return"
grand_parent: The Trax book
nav_order: 4
snippet_context: none
follows: book/refunding-a-return/the-train
---

# 16.4 Schedule it

The check accepts a return and the return is `Accepted`. Now it also schedules the refund, once,
with two retries. The customer gets their answer straight away; the refund happens after, on the
worker, however long its retries take.

`Shopfront.Core/Trains/ReturnOrder/Junctions/ScheduleRefundJunction.cs`:

```csharp compile=app file=Shopfront.Core/Trains/ReturnOrder/Junctions/ScheduleRefundJunction.cs
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Shopfront.Data;
using Shopfront.Trains.RefundReturn;
using Shopfront.Trains.RefundReturn.Models;
using Trax.Effect.Services.EffectJunction;
using Trax.Scheduler.Services.TraxScheduler;

namespace Shopfront.Trains.ReturnOrder.Junctions;

// An accepted return is refunded by a run of its own, scheduled once with retries: a refund that
// fails part way is tried again, without the customer waiting on it. A refused return refunds
// nothing. The order is read here, where the customer is the caller, because the refund runs on
// the worker, where nobody is.
internal sealed class ScheduleRefundJunction(IShopfrontDbContext db, ITraxScheduler scheduler)
    : EffectJunction<(ReturnOrderInput Return, ReturnOrderOutput Check), ReturnOrderOutput>
{
    public const int MaxRetries = 2;

    public override async Task<ReturnOrderOutput> Run(
        (ReturnOrderInput Return, ReturnOrderOutput Check) input
    )
    {
        if (!input.Check.Accepted)
            return input.Check;

        var orderId = Guid.Parse(input.Return.OrderId, CultureInfo.InvariantCulture);
        var order = await db
            .Orders.AsNoTracking()
            .SingleAsync(o => o.Id == orderId, CancellationToken)
            .ConfigureAwait(false);

        await scheduler
            .ScheduleOnceAsync<IRefundReturnTrain, RefundReturnInput, RefundOutcome>(
                $"refund-{input.Return.OrderId}",
                new RefundReturnInput
                {
                    OrderId = input.Return.OrderId,
                    CustomerId = order.CustomerId,
                    Reason = input.Return.Reason,
                    Paid = order.Total,
                    TransactionId = order.TransactionId,
                },
                TimeSpan.Zero,
                options => options.MaxRetries(MaxRetries),
                CancellationToken
            )
            .ConfigureAwait(false);
        return input.Check;
    }
}
```

`Shopfront.Core/Trains/ReturnOrder/ReturnOrderTrain.cs`:

```csharp compile=app file=Shopfront.Core/Trains/ReturnOrder/ReturnOrderTrain.cs
using Shopfront.Auth;
using Shopfront.Trains.ReturnOrder.Junctions;
using Trax.Core.Functional;
using Trax.Effect.Attributes;
using Trax.Effect.Services.ServiceTrain;

namespace Shopfront.Trains.ReturnOrder;

// Run by a return's Checking state, for the customer who owns the return.
[TraxAuthorize(Roles = Roles.Customer)]
public class ReturnOrderTrain : ServiceTrain<ReturnOrderInput, ReturnOrderOutput>, IReturnOrderTrain
{
    protected override Task<Either<Exception, ReturnOrderOutput>> Junctions() =>
        Chain<CheckTheOrderJunction>().Chain<ScheduleRefundJunction>().Resolve();
}
```

- **The order is read here.** `ReturnOrder` runs for the return's owner, so the shop's query
  filter shows it her order. The refund runs for nobody, so it gets the amount and the charge in
  its input instead.
- **The external id is the order's.** `refund-{OrderId}` names the job, so the same order is not
  refunded by two jobs.
- **`MaxRetries(2)`** runs the refund at most three times, with the backoff from chapter 10: five
  seconds, then ten, in Development.
- **The input does not change between attempts.** A retry takes the failed run's answers, or
  starts from its checkpoint, only when its input is the same. Everything in `RefundReturnInput`
  is fixed when the job is scheduled.

`ScheduleOnceAsync` needs `ITraxScheduler`, which is in `Trax.Scheduler`. The library references
it now:

`Shopfront.Core/Shopfront.Core.csproj`:

```xml file=Shopfront.Core/Shopfront.Core.csproj
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <RootNamespace>Shopfront</RootNamespace>
  </PropertyGroup>

  <ItemGroup>
    <!-- The junctions are internal; their tests are the one project that may see them. -->
    <InternalsVisibleTo Include="Shopfront.Tests" />
  </ItemGroup>

  <ItemGroup>
    <FrameworkReference Include="Microsoft.AspNetCore.App" />
  </ItemGroup>

  <ItemGroup>
    <!-- The two the web project's implicit usings gave the code that moved here. -->
    <Using Include="Microsoft.Extensions.DependencyInjection" />
    <Using Include="Microsoft.Extensions.Logging" />
  </ItemGroup>

  <ItemGroup>
    <PackageReference Include="Npgsql.EntityFrameworkCore.PostgreSQL" />
    <PackageReference Include="Trax.Api.Auth" />
    <PackageReference Include="Trax.Core" />
    <PackageReference Include="Trax.Effect" />
    <PackageReference Include="Trax.Effect.Data.Postgres" />
    <PackageReference Include="Trax.StateMachine.Persistence" />
    <PackageReference Include="Trax.Mediator" />
    <PackageReference Include="Trax.Scheduler" />
  </ItemGroup>

  <ItemGroup>
    <!-- Each machine's committed corpus, which it replays to check itself. -->
    <EmbeddedResource
      Include="..\machines\checkout\differential.json"
      LogicalName="machines/checkout/differential.json"
      Condition="Exists('..\machines\checkout\differential.json')"
    />
  </ItemGroup>
</Project>
```

Register the fakes and the return reader with the rest:

`Shopfront.Core/Extensions/ShopfrontServiceCollectionExtensions.cs`:

```csharp compile=app file=Shopfront.Core/Extensions/ShopfrontServiceCollectionExtensions.cs
using Microsoft.EntityFrameworkCore;
using Shopfront.Auth;
using Shopfront.Couriers;
using Shopfront.Data;
using Shopfront.Failures;
using Shopfront.Fraud;
using Shopfront.Inventory;
using Shopfront.Mail;
using Shopfront.Payments;
using Shopfront.Returns;
using Shopfront.Staff;
using Shopfront.Suppliers;
using Shopfront.Warehouse;
using Trax.Core.Decisions;
using Trax.Effect.Services.FailureClassifier;

namespace Shopfront.Extensions;

public static class ShopfrontServiceCollectionExtensions
{
    // Everything Shopfront's trains need, apart from Trax itself. Every process that runs the
    // trains calls it, because Trax checks every train's chain when a process starts.
    public static IServiceCollection AddShopfront(
        this IServiceCollection services,
        string connectionString
    ) =>
        services
            // One context per scope, built for that scope's caller: a pool would share it.
            .AddDbContextFactory<ShopfrontDbContext>(
                options => options.UseNpgsql(connectionString),
                ServiceLifetime.Scoped
            )
            .AddScoped<IShopfrontDbContext>(sp =>
                sp.GetRequiredService<IDbContextFactory<ShopfrontDbContext>>().CreateDbContext()
            )
            .AddScoped<IShopfrontCaller, TraxShopfrontCaller>()
            .AddScoped<Catalogue>()
            .AddSingleton<FakePaymentProvider>()
            .AddSingleton<IPaymentProvider>(sp => sp.GetRequiredService<FakePaymentProvider>())
            .AddSingleton<IRefundProvider>(sp => sp.GetRequiredService<FakePaymentProvider>())
            .AddSingleton<IFailureClassifier, ShopfrontFailureClassifier>()
            .AddSingleton<IDecider>(FraudRules.Live())
            .AddSingleton<ICandidateFraudDecider, StricterFraudRules>()
            // The refund's questions go to the return reader, named on the step that asks them.
            .AddSingleton<ReturnReader>()
            .AddSingleton<FakeCustomerMailer>()
            .AddSingleton<ICustomerMailer>(sp => sp.GetRequiredService<FakeCustomerMailer>())
            .AddSingleton<IStaffNotifier, LoggingStaffNotifier>()
            .AddSingleton<FakeSupplier>()
            .AddSingleton<ISupplier>(sp => sp.GetRequiredService<FakeSupplier>())
            .AddSingleton<IWarehouse, FakeWarehouse>()
            .AddSingleton<ICourier, FakeCourier>();
}
```

- **One fake behind two interfaces.** `FakePaymentProvider` is registered once and handed out as
  both `IPaymentProvider` and `IRefundProvider`, so a test reads the refunds it made from the same
  instance the train used. The mailer is registered the same way.
- **The return reader is registered as itself,** not as `IDecider`: the fraud rules are the
  shop's `IDecider`, and the refund names the reader with `DecidedBy`.

The worker runs the refund with no change: it scans the library for trains, and `AddTraxWorker`
registers the scheduler the check calls.

## SDK Reference

> [ITraxScheduler](/docs/sdk-reference/scheduler-api/i-trax-scheduler) | [Manifest management](/docs/sdk-reference/scheduler-api/manifest-management) | [How retries work](/docs/scheduler/how-retries-work)

---

Next: [16.5 When it fails](/docs/book/refunding-a-return/when-it-fails)
