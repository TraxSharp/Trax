---
title: "6.6 Sign in, and run trains as the caller"
description: "Chapter 6 of the Trax book, section 6: Sign in, and run trains as the caller."
type: tutorial
area: general
parent: "6. Customers and staff"
grand_parent: The Trax book
nav_order: 6
snippet_context: none
follows: book/customers-and-staff/a-customer-reads-their-own-orders
---

# 6.6 Sign in, and run trains as the caller

`Program.cs`:

```csharp compile=app file=Program.cs
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Shopfront.Data;
using Shopfront.Extensions;
using Shopfront.Trains.PlaceOrder;
using Trax.Api.Auth;
using Trax.Api.Auth.Jwt;
using Trax.Api.Exceptions;
using Trax.Api.Extensions;
using Trax.Core.Exceptions;
using Trax.Effect.Data.Postgres.Extensions;
using Trax.Effect.Data.Services.DomainContext;
using Trax.Effect.Extensions;
using Trax.Effect.JunctionProvider.Progress.Extensions;
using Trax.Mediator.Extensions;
using Trax.Mediator.Services.TrainExecution;

var builder = WebApplication.CreateBuilder(args);

var connectionString =
    builder.Configuration.GetConnectionString("Shopfront")
    ?? throw new InvalidOperationException("ConnectionStrings:Shopfront is not set.");

builder.Services.AddShopfront(connectionString);

// Tokens from Auth:Authority for Auth:Audience; in Development, from its own /dev/token.
builder.Services.AddTraxJwtAuth(builder.Configuration, builder.Environment);
builder.Services.AddAuthorization();

builder.Services.AddTrax(trax =>
    trax.AddEffects(effects => effects.UsePostgres(connectionString).RecordRuns(junctionData: true))
        .AddMediator(typeof(Program).Assembly)
);
builder.Services.AddTraxApi();

var app = builder.Build();

await app.Services.EnsureSchemaCreatedAsync<ShopfrontDbContext>();

app.UseAuthentication();
app.UseAuthorization();

app.MapPost(
        "/orders",
        async (PlaceOrderInput input, ITrainExecutionService trains, CancellationToken ct) =>
        {
            try
            {
                var run = await trains.RunAsync(
                    typeof(IPlaceOrderTrain).FullName!,
                    JsonSerializer.Serialize(input),
                    ct
                );
                return Results.Ok(run.Output);
            }
            catch (TrainAuthorizationException)
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }
            catch (TrainException ex)
            {
                return Results.UnprocessableEntity(ex.Message);
            }
        }
    )
    .RequireAuthorization(TraxAuthClaimTypes.TraxAuthPolicy);

app.MapGet(
        "/orders",
        async (IShopfrontDbContext db, CancellationToken ct) =>
            await db
                .Orders.OrderBy(o => o.PlacedAt)
                .Select(o => new
                {
                    o.Id,
                    o.CustomerId,
                    o.Total,
                    o.PlacedAt,
                })
                .ToListAsync(ct)
    )
    .RequireAuthorization(TraxAuthClaimTypes.TraxAuthPolicy);

app.MapTraxDevTokens();

await app.RunAsync();
```

From the top:

- **`AddTraxJwtAuth(builder.Configuration, builder.Environment)`** registers the JWT scheme as
  `TraxJwt`, and the services that turn a signed-in caller into `TraxPrincipal` and `TraxCaller`.
  Anywhere but Development it checks tokens against the identity provider named by `Auth:Authority`
  and `Auth:Audience`, and refuses to start without them. In Development it registers its own
  issuer instead. The rest of the application sees only the caller, so nothing else differs.
- **`AddTraxApi`** registers the service that checks `[TraxAuthorize]`. Leave it out and the host
  does not start; that is below.
- **`RequireAuthorization(TraxAuthClaimTypes.TraxAuthPolicy)`** on each endpoint signs the caller
  in with Trax's schemes and refuses anyone who is not, with a `401`. The Trax scheme is never the
  application's default, so an endpoint that says nothing signs nobody in.
- **`POST /orders`** runs `PlaceOrder` through `ITrainExecutionService`, by its interface's name and
  with its input as JSON. That is the path that checks `[TraxAuthorize]`: a member of staff is
  signed in, so passes the endpoint, and is refused by the train with a `403`.
- **`GET /orders`** queries the orders. It has no `Where`: the query filter is the rule.
- **`MapTraxDevTokens`** maps `POST /dev/token`, which mints a token for a name and roles, in
  Development only. Anywhere else it maps nothing.

## SDK Reference

> [AddTraxJwtAuth](/docs/sdk-reference/api-auth/add-trax-jwt-auth) | [TraxAuthorize](/docs/sdk-reference/attributes/trax-authorize) | [TraxCaller](/docs/sdk-reference/api-auth/trax-caller) | [Chain](/docs/sdk-reference/train-methods/chain) | [ITrainExecutionService](/docs/sdk-reference/mediator-api/i-train-execution-service) | [Scope a data context to the caller](/docs/effect/scope-a-data-context-to-the-caller) | [Effect data testing](/docs/sdk-reference/testing/effect-data-testing) | [TraxHubTests](/docs/sdk-reference/testing/graphql-testing) | [TrainTestHost](/docs/sdk-reference/testing/mediator-testing)

---

Next: [6.7 Try it](/docs/book/customers-and-staff/try-it)
