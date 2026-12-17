---
title: Make a junction cancellable
description: "How to pass a CancellationToken into a train and through every call a junction makes, bound a slow call, let a run stop from another host, and test it."
type: how-to
area: trains
nav_order: 4
source:
  - Trax.Core/src/Trax.Core/Junction/Junction.cs
  - Trax.Effect/src/Trax.Effect.JunctionProvider.Progress/Extensions/ServiceExtensions.cs
---

# Make a junction cancellable

A junction stops early only where it hands its token to something that can stop. These steps
make that happen; why the token works the way it does is in
[How cancellation works](/docs/cross-cutting/cancellation-tokens).

## 1. Pass a token to the train

Give `Run`, or `RunAsync` on the train bus, the token of whatever started the work. In ASP.NET
Core that is the request's token, which fires when the client disconnects:

```csharp compile=cancel
using Trax.Mediator.Services.TrainBus;

app.MapPost(
    "/orders",
    async (CreateOrderRequest request, ITrainBus trainBus, CancellationToken ct) =>
        await trainBus.RunAsync<OrderResult>(request, ct)
);
```

A train the scheduler runs already gets the worker's token. You pass one only where your code
starts the run.

## 2. Pass `this.CancellationToken` to every async call

The chain sets the junction's `CancellationToken` before it calls `Run`. Hand it to each call that
takes one:

```csharp compile=cancel
using Trax.Core.Junction;

public class FetchQuoteJunction(IHttpClientFactory httpFactory) : Junction<QuoteRequest, Quote>
{
    public override async Task<Quote> Run(QuoteRequest input)
    {
        var client = httpFactory.CreateClient();

        var response = await client.GetAsync(input.Url, CancellationToken);
        response.EnsureSuccessStatusCode();

        var quote = await response.Content.ReadFromJsonAsync<Quote>(CancellationToken);
        return quote ?? throw new InvalidOperationException("The quote service returned no body.");
    }
}
```

The same goes for EF Core queries and saves on your own `DbContext`, `Task.Delay`, channel writes
and stream reads:

```csharp compile=cancel
using Microsoft.EntityFrameworkCore;
using Trax.Core.Junction;

public class LoadCustomerJunction(ShopDbContext db) : Junction<CustomerId, Customer>
{
    public override async Task<Customer> Run(CustomerId input) =>
        await db.Customers.FirstOrDefaultAsync(c => c.Id == input.Value, CancellationToken)
        ?? throw new KeyNotFoundException($"Customer {input.Value} not found");
}
```

### Pass it through every layer

The token stops only the calls it reaches. A service the junction calls has to pass it on as well,
and the compiler does not hold it to that when its token parameter has a default:

```csharp fragment
public class ImportFeedJunction(IFeedService feed) : Junction<FeedRequest, FeedRows>
{
    public override Task<FeedRows> Run(FeedRequest input) =>
        feed.FetchAsync(input, CancellationToken); // the junction passes it
}

public class FeedService(IFeedReader reader) : IFeedService
{
    public Task<FeedRows> FetchAsync(FeedRequest input, CancellationToken ct = default) =>
        reader.ReadAsync(input.Url); // compiles, and ct goes no further
}
```

Cancel that run while `ReadAsync` is waiting on a server that has stopped sending, and nothing
reaches the wait. The junction's own call took the token, but the read never saw it, so the run
lasts until the process ends. Two habits close the gap:

- **Give a token parameter no default** on the services your junctions call, so every caller has
  to pass one. A default belongs on a public API whose callers may have no token to give.
- **Build under [Trax.Analyzers](/docs/reference/analyzers).** Its rule TRX0040, an error in the
  profile, reports a call that passes no token while one is in scope, a junction's
  `CancellationToken` property included, and a call that leaves an optional token parameter at its
  default. The `ReadAsync` call above fails the build.

### Pass it to a streamed body

`HttpClient.Timeout` covers a request until its response headers arrive. With
`HttpCompletionOption.ResponseHeadersRead`, which streams a large body rather than buffering it,
the body is read after that, and no timeout covers the read: a server that sends its headers and
then stops sending leaves it waiting for ever. Only the token ends it, so pass it to
`ReadAsStreamAsync` and to every read of the stream:

```csharp compile=cancel
using Trax.Core.Junction;

public class DownloadFeedJunction(IHttpClientFactory httpFactory) : Junction<FeedRequest, FeedRows>
{
    public override async Task<FeedRows> Run(FeedRequest input)
    {
        var client = httpFactory.CreateClient();
        using var response = await client.GetAsync(
            input.Url,
            HttpCompletionOption.ResponseHeadersRead,
            CancellationToken
        );
        response.EnsureSuccessStatusCode();

        await using var body = await response.Content.ReadAsStreamAsync(CancellationToken);
        using var reader = new StreamReader(body);
        var lines = new List<string>();
        while (await reader.ReadLineAsync(CancellationToken) is { } line)
            lines.Add(line);

        return new FeedRows(lines);
    }
}
```

### Give a call outside the process its own deadline

A run's timeout is long (20 minutes unless the manifest sets one), and one call that hangs spends
all of it. A call to another system can have a deadline of its own, shorter than the run's, on a
token linked to the junction's:

```csharp compile=cancel
using Trax.Core.Junction;

public class FetchRatesJunction(IRatesClient rates) : Junction<RatesRequest, Rates>
{
    public override async Task<Rates> Run(RatesRequest input)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        deadline.CancelAfter(TimeSpan.FromMinutes(2));
        try
        {
            return await rates.GetAsync(input, deadline.Token);
        }
        catch (OperationCanceledException ex) when (!CancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("The rates service did not answer within two minutes.", ex);
        }
    }
}
```

The linked token is cancelled when the run is, so the run's own cancel still gets through, and the
filter lets it pass as a cancellation. When only the deadline fired, an `OperationCanceledException`
would already be recorded as a failure, since nothing asked the run to stop, but its message would
say only that an operation was cancelled. The `TimeoutException` says which call ran out of time.

## 3. Check the token in long loops

A loop of work that takes no token, such as CPU-bound work or a call to a library without a token
overload, checks it once per iteration:

```csharp compile=cancel
using Trax.Core.Junction;

public class ResizeImagesJunction(IImageResizer resizer) : Junction<ImageBatch, ResizedImages>
{
    public override Task<ResizedImages> Run(ImageBatch input)
    {
        var resized = new List<byte[]>();

        foreach (var image in input.Images)
        {
            CancellationToken.ThrowIfCancellationRequested();
            resized.Add(resizer.Resize(image));
        }

        return Task.FromResult(new ResizedImages(resized));
    }
}
```

Throw the `OperationCanceledException` that `ThrowIfCancellationRequested` raises; do not catch it.
While the token is cancelled, the chain treats it as cancellation rather than as the junction's
failure.

A `catch (Exception)` catches it as well. A junction that carries on past other failures, such as
a cleanup whose failure it only logs, lets the run's own cancellation through with a filter:

```csharp compile=cancel
using Microsoft.Extensions.Logging;
using Trax.Core.Junction;

public class PruneCacheJunction(ICacheStore cache, ILogger<PruneCacheJunction> logger)
    : Junction<PruneRequest, PruneRequest>
{
    public override async Task<PruneRequest> Run(PruneRequest input)
    {
        try
        {
            await cache.PruneAsync(input.OlderThan, CancellationToken);
        }
        catch (Exception ex)
            when (!(ex is OperationCanceledException && CancellationToken.IsCancellationRequested))
        {
            logger.LogWarning(ex, "Pruning the cache failed; the run carries on.");
        }

        return input;
    }
}
```

Without the filter, a cancel that lands during `PruneAsync` is logged as a failed prune and the
junction returns normally. The chain stops the run before the next junction, but if this is the
last one, the run is recorded `Completed` although it was cancelled.

## 4. Let a run stop from another host

A cancel from the dashboard or `CancelAsync`, and a scheduler timeout, reach a run on another host
only through a database flag that is read before each `EffectJunction`. To make a junction a point
where such a run can stop, derive it from `EffectJunction` instead of `Junction`:

```csharp compile=cancel
using Trax.Effect.Services.EffectJunction;

public class SendInvoiceJunction(IInvoiceSender sender) : EffectJunction<Invoice, InvoiceReceipt>
{
    public override Task<InvoiceReceipt> Run(Invoice input) =>
        sender.SendAsync(input, CancellationToken);
}
```

and register the check with `AddJunctionProgress()`:

```csharp compile
using Trax.Effect.Data.Postgres.Extensions;
using Trax.Effect.Extensions;
using Trax.Effect.JunctionProvider.Progress.Extensions;

services.AddTrax(trax => trax
    .AddEffects(effects => effects
        .UsePostgres(connectionString)
        .AddJunctionProgress()
    )
);
```

The flag is read before the junction starts, so it does not interrupt a junction already running.
A run on the same host as the cancel is stopped at once through its token either way.

## 5. Test it

Run the train with a token you control. A pre-cancelled token runs no junction, and the junction
sees the token it was given:

```csharp fragment
[Test]
public async Task A_cancelled_token_runs_no_junction()
{
    using var cts = new CancellationTokenSource();
    cts.Cancel();
    var junction = new CountingJunction();
    var train = new SingleJunctionTrain(junction);

    var act = () => train.Run("input", cts.Token);

    await act.Should().ThrowAsync<OperationCanceledException>();
    junction.ExecutionCount.Should().Be(0);
}

[Test]
public async Task The_junction_receives_the_token()
{
    using var cts = new CancellationTokenSource();
    var junction = new TokenCapturingJunction();
    var train = new SingleJunctionTrain(junction);

    await train.Run("input", cts.Token);

    junction.CapturedToken.Should().Be(cts.Token);
}
```

The helpers are a train and two junctions written for the test:

```csharp compile
using Trax.Core.Functional;
using Trax.Core.Junction;
using Trax.Core.Train;

public class SingleJunctionTrain(Junction<string, string> junction) : Train<string, string>
{
    protected override Task<Either<Exception, string>> Junctions() => Chain(junction).Resolve();
}

public class CountingJunction : Junction<string, string>
{
    public int ExecutionCount { get; private set; }

    public override Task<string> Run(string input)
    {
        ExecutionCount++;
        return Task.FromResult(input);
    }
}

public class TokenCapturingJunction : Junction<string, string>
{
    public CancellationToken CapturedToken { get; private set; }

    public override Task<string> Run(string input)
    {
        CapturedToken = CancellationToken;
        return Task.FromResult(input);
    }
}
```

To test a cancel that arrives mid-junction, give the junction a `Task.Delay` on its token and
cancel the source with `CancelAfter`; the run throws `OperationCanceledException`.

### Test a dependency that stops answering

To check that the token reaches the bottom layer, give the train a dependency that never answers
unless it is cancelled, cancel the run, and check that it ends. Bound the wait in the test, so a
token that does not get through fails the test instead of hanging it:

```csharp fragment
public class StalledFeedReader : IFeedReader
{
    public async Task<FeedRows> ReadAsync(string url, CancellationToken ct)
    {
        await Task.Delay(Timeout.Infinite, ct);
        throw new UnreachableException();
    }
}

[Test]
public async Task A_cancel_ends_a_read_that_has_stopped()
{
    using var cts = new CancellationTokenSource();
    var train = new ImportFeedTrain(new ImportFeedJunction(new FeedService(new StalledFeedReader())));

    var run = train.Run(new FeedRequest("https://feed.example"), cts.Token);
    cts.CancelAfter(TimeSpan.FromMilliseconds(100));

    var first = await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(10)));
    first.Should().BeSameAs(run, "the cancel has to reach the read, or the run never ends");
    var act = () => run;
    await act.Should().ThrowAsync<OperationCanceledException>();
}
```

With the `FeedService` from [Pass it through every layer](#pass-it-through-every-layer), the test
fails at the `BeSameAs`. For a streamed body, the stalled dependency is a `Stream` whose
`ReadAsync` returns a few bytes and then waits on `Task.Delay(Timeout.Infinite, ct)`.

## SDK Reference

> [Run / RunEither](/docs/sdk-reference/train-methods/run) | [RunAsync](/docs/sdk-reference/mediator-api/i-train-bus) | [AddJunctionProgress](/docs/sdk-reference/configuration/add-junction-progress) | [CancelAsync](/docs/sdk-reference/scheduler-api/manifest-management)
