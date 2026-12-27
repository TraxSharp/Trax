---
title: "6.5 A customer reads their own orders"
description: "Chapter 6 of the Trax book, section 5: A customer reads their own orders."
type: tutorial
area: general
parent: "6. Customers and staff"
grand_parent: The Trax book
nav_order: 5
snippet_context: none
follows: book/customers-and-staff/who-may-run-placeorder
---

# 6.5 A customer reads their own orders

`[TraxAuthorize]` decides who may run a train. It cannot decide which rows a query returns: a
customer may read orders, but only their own. That rule belongs to the data, so it is written once
on the context, as a query filter every query of `Orders` gets, rather than as a `Where` every
query has to remember.

The filter needs to know who is reading, so the context takes `TraxCaller`, the same view of the
caller the train's first step reads.

`Data/ShopfrontDbContext.cs`:

```csharp compile=app file=Data/ShopfrontDbContext.cs
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Shopfront.Auth;
using Shopfront.Data.Models;
using Trax.Api.Auth;
using Trax.Effect.Data.Services.DomainContext;
using Trax.Mediator.Services.TrustedExecution;

namespace Shopfront.Data;

public class ShopfrontDbContext : DomainDataContext<ShopfrontDbContext>, IShopfrontDbContext
{
    // Who reads the orders: the signed-in customer. Staff read them all.
    private readonly TraxCaller caller;

    [ActivatorUtilitiesConstructor]
    public ShopfrontDbContext(DbContextOptions<ShopfrontDbContext> options, TraxCaller caller)
        : base(options) => this.caller = caller;

    // Built with no caller, by the EF tools or a test: nobody is signed in, so it sees no orders.
    public ShopfrontDbContext(DbContextOptions<ShopfrontDbContext> options)
        : this(options, new TraxCaller(new HttpContextAccessor(), new TrustedExecutionScope())) { }

    public DbSet<Product> Products => Set<Product>();
    public DbSet<Order> Orders => Set<Order>();

    protected override string Schema => "shop";

    // The migrations' history goes in the shop's own schema, beside its tables.
    protected override bool MigrationsHistoryInSchema => true;

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Product>(product =>
        {
            product.HasKey(p => p.Sku);
            product.Property(p => p.Price).HasPrecision(10, 2);
            product.HasData(
                new Product
                {
                    Sku = "MUG",
                    Name = "Mug",
                    Price = 12.00m,
                    Stock = 10,
                },
                new Product
                {
                    Sku = "TEE",
                    Name = "T-shirt",
                    Price = 25.00m,
                    Stock = 3,
                },
                new Product
                {
                    Sku = "CAP",
                    Name = "Cap",
                    Price = 18.50m,
                    Stock = 0,
                }
            );
        });

        modelBuilder.Entity<Order>(order =>
        {
            order.Property(o => o.Total).HasPrecision(10, 2);
            order.HasIndex(o => o.CustomerId);
            order.HasMany(o => o.Items).WithOne().HasForeignKey(i => i.OrderId);
            // A customer reads their own orders; staff read them all; nobody else reads any.
            order.HasQueryFilter(o =>
                caller.IsInRole(Roles.Staff)
                || (caller.UserKey != null && o.CustomerId == caller.UserKey)
            );
        });

        modelBuilder.Entity<OrderItem>(item =>
        {
            item.Property(i => i.UnitPrice).HasPrecision(10, 2);
            // An item is readable exactly when its order is.
            item.HasQueryFilter(i =>
                caller.IsInRole(Roles.Staff)
                || Set<Order>()
                    .Any(o =>
                        o.Id == i.OrderId
                        && caller.UserKey != null
                        && o.CustomerId == caller.UserKey
                    )
            );
        });
    }
}
```

The filter is written against the field `caller`, and Entity Framework reads that field again for
each context, so every context filters for its own caller. A context with nobody signed in sees no
orders at all: the filter fails closed.

`MigrationsHistoryInSchema` does nothing yet. Chapter 20 moves the schema to EF migrations, and
then EF's history table goes in `shop` beside the tables it describes.

`[ActivatorUtilitiesConstructor]` tells the container which constructor to use. The other one is
for code that builds a context by hand with no caller, such as the EF tools and the guard that reads
the model.

A context that holds its caller cannot come from a pool, which builds contexts from their options
alone and reuses them across callers. `AddDomainDataContext` sees the constructor that takes more
than options and registers a factory per scope instead, so `AddShopfront` does not change.

## SDK Reference

> [AddTraxJwtAuth](/docs/sdk-reference/api-auth/add-trax-jwt-auth) | [TraxAuthorize](/docs/sdk-reference/attributes/trax-authorize) | [TraxCaller](/docs/sdk-reference/api-auth/trax-caller) | [Chain](/docs/sdk-reference/train-methods/chain) | [ITrainExecutionService](/docs/sdk-reference/mediator-api/i-train-execution-service) | [Scope a data context to the caller](/docs/effect/scope-a-data-context-to-the-caller) | [Effect data testing](/docs/sdk-reference/testing/effect-data-testing) | [TraxHubTests](/docs/sdk-reference/testing/graphql-testing) | [TrainTestHost](/docs/sdk-reference/testing/mediator-testing)

---

Next: [6.6 Sign in, and run trains as the caller](/docs/book/customers-and-staff/sign-in-and-run-trains-as-the-caller)
