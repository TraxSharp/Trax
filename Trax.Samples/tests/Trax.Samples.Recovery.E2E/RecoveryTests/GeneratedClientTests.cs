using Microsoft.AspNetCore.Mvc.Testing;
using Trax.Client;
using Trax.Core.Extensions;
using Trax.Samples.Recovery.Auth;
using Trax.Samples.Recovery.E2E.Generated;

namespace Trax.Samples.Recovery.E2E.RecoveryTests;

/// <summary>
/// The .NET client <c>trax client --target dotnet --manifest</c> writes from the page's committed manifest and
/// documents (under <c>Generated/</c>) talks to the running host: it starts and drives an <c>order</c>, reads it back,
/// and runs a train the page's documents reach, each by the persisted id the host registered, with no document text
/// sent.
/// </summary>
[Property(
    "adr",
    "Trax.Docs/adr/0048-a-machine-is-served-as-a-typed-api-and-the-server-applies-every-transition.md"
)]
public class GeneratedClientTests
{
    private HttpClient? _http;

    [SetUp]
    public void Connect()
    {
        _http = SharedRecoverySetup.Factory.CreateClient(
            new WebApplicationFactoryClientOptions { AllowAutoRedirect = false }
        );
        _http.DefaultRequestHeaders.Add("X-Api-Key", DemoKeys.Operator);
    }

    [TearDown]
    public void Disconnect() => _http?.Dispose();

    [Test]
    public async Task The_generated_client_drives_an_order_and_a_train_by_the_hosts_ids()
    {
        var sent = new List<TraxRequest>();
        var transport = Transport();
        var recovery = new RecoveryClient(new Recording(transport, sent));

        var started = await recovery.Order.StartAsync();
        started.Succeeded.Should().BeTrue(started.Message);
        var id = started.Data.NotNull().Id ?? throw new InvalidOperationException("No id.");
        var added = await recovery.Order.AddItemAsync(id, new NewItemInput { Item = "Margherita" });
        var read = await recovery.Order.GetAsync(id);
        var refused = await recovery.Order.PlaceOrderAsync(Guid.NewGuid());
        var armed = await recovery.OrderTroubleAsync(
            new OrderTroubleInput { Trouble = OrderTrouble.None }
        );

        added.Succeeded.Should().BeTrue(added.Message);
        added.Data.NotNull().State.Should().Be(OrderMachineState.Cart);
        added.Data.Context.NotNull().Items.Should().Equal("Margherita");
        read.Data.NotNull().Revision.Should().Be(added.Data.Revision);
        (refused.Data?.Problem is not null || refused.Errors.Count > 0)
            .Should()
            .BeTrue("an instance that is not there is refused");
        armed.Succeeded.Should().BeTrue(armed.Message);
        armed.Data.NotNull().Output.NotNull().Trouble.Should().Be(OrderTrouble.None);
        sent.Should().HaveCount(5);
        sent.Select(transport.Payload)
            .Should()
            .OnlyContain(
                p => p.ContainsKey("id") && !p.ContainsKey("query"),
                "every document goes by the id the host registered, never as text"
            );
    }

    private TraxHttpTransport Transport() =>
        new(
            new TraxHttpTransportOptions
            {
                Http = _http.NotNull(),
                Endpoint = new Uri("/trax/graphql", UriKind.Relative),
                HandlerFollowsNoRedirects = true,
            }
        );

    // Keeps every request it passes on, so the test can say how each was sent.
    private sealed class Recording(ITraxTransport inner, List<TraxRequest> sent) : ITraxTransport
    {
        public Task<TraxAnswer> ExecuteAsync(
            TraxRequest request,
            CancellationToken cancellationToken = default
        )
        {
            sent.Add(request);
            return inner.ExecuteAsync(request, cancellationToken);
        }

        public IDisposable Subscribe(TraxRequest request, ISubscriptionSink sink)
        {
            sent.Add(request);
            return inner.Subscribe(request, sink);
        }
    }
}
