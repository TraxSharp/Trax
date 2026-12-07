using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Trax.Api.GraphQL.Audit;
using Trax.Api.GraphQL.Contracts;
using Trax.Api.Tests.AuthE2E;
using Trax.Api.Tests.Contracts;
using Trax.Core.Extensions;

namespace Trax.Api.Tests;

/// <summary>
/// <c>AddAudit</c> audits every schema Trax builds: a contract field's request leaves one entry,
/// as a trax schema request does, marked with the contract's name; on a host that serves only
/// contracts too.
/// </summary>
public partial class AddContractSchemaTests
{
    [Test]
    public async Task A_contract_request_on_a_host_with_audit_leaves_one_entry_naming_the_contract()
    {
        var audited = new AuditedEntries();
        await using var host = await StartAsync(
            Full,
            trains: r => InTheContract(r) || r.ServiceType == typeof(IEchoTrain),
            graphql: g => g.AddAudit<RecordingAuditSink>(o => o.FlushInterval = Flush),
            more: s => s.AddSingleton(audited)
        );

        await PostAsync(host, "query Discover { server { name } }", apiKey: null);

        var entry = await audited.FirstAsync();
        entry.OperationName.Should().Be("Discover");
        entry.Document.Should().Contain("server");
        entry.Success.Should().BeTrue();
        entry.Metadata.Should().ContainKey(TraxAuditEntry.SchemaKey);
        entry.Metadata?[TraxAuditEntry.SchemaKey].Should().Be("tracker");
        await audited.SettleAsync().ConfigureAwait(false);
        audited.Entries.Should().ContainSingle();
    }

    [Test]
    public async Task A_contract_request_on_a_host_that_serves_only_contracts_is_audited()
    {
        var audited = new AuditedEntries();
        await using var host = await StartAsync(
            Full,
            trains: InTheContract,
            graphql: g => g.AddAudit<RecordingAuditSink>(o => o.FlushInterval = Flush),
            more: s => s.AddSingleton(audited)
        );

        await PostAsync(host, "query Discover { server { name } }", apiKey: null);

        var entry = await audited.FirstAsync();
        entry.OperationName.Should().Be("Discover");
        entry.Metadata?[TraxAuditEntry.SchemaKey].Should().Be("tracker");
        await audited.SettleAsync().ConfigureAwait(false);
        audited.Entries.Should().ContainSingle();
    }

    [Test]
    public async Task An_unauthenticated_request_to_a_contract_field_that_needs_sign_in_is_audited_as_refused()
    {
        var audited = new AuditedEntries();
        await using var host = await StartAsync(
                Full,
                trains: InTheContract,
                graphql: g => g.AddAudit<RecordingAuditSink>(o => o.FlushInterval = Flush),
                more: s => s.AddSingleton(audited)
            )
            .ConfigureAwait(false);

        await PostAsync(
                host,
                """query Item { item(owner: "acme", repo: "widgets", number: 7) { title } }""",
                apiKey: null
            )
            .ConfigureAwait(false);

        var entry = await audited.FirstAsync().ConfigureAwait(false);
        entry.OperationName.Should().Be("Item");
        entry.Success.Should().BeFalse();
        entry.Metadata.NotNull()[TraxAuditEntry.SchemaKey].Should().Be("tracker");
        await audited.SettleAsync().ConfigureAwait(false);
        audited.Entries.Should().ContainSingle();
    }

    [Test]
    public async Task A_contract_subscription_event_whose_answer_fails_is_audited_as_an_event_error()
    {
        TrackerAnswers.Set<TrackerSessionTopic, string>(t => "tracker.session." + t.Id);
        TrackerAnswers.Set<TrackerSessionRead, TrackerSession>(_ =>
            throw new InvalidOperationException("The session store is down.")
        );
        var audited = new AuditedEntries();
        await using var host = await StartAsync(
                Sessions,
                graphql: g => g.AddAudit<RecordingAuditSink>(o => o.FlushInterval = Flush),
                more: s => s.AddSingleton(audited)
            )
            .ConfigureAwait(false);
        using var socket = await SubscribeAsync(host, AdminKey, "s1").ConfigureAwait(false);

        var sender =
            host.Services.GetRequiredService<HotChocolate.Subscriptions.ITopicEventSender>();
        var failed = audited.MatchingAsync(e =>
            e.Metadata is { } m
            && m.TryGetValue("subscriptionEvent", out var kind)
            && string.Equals(kind, "error", StringComparison.Ordinal)
        );
        // The subscribe frame can reach the server before its topic is registered, so the event
        // is sent until the error is recorded.
        while (!failed.IsCompleted)
        {
            await sender
                .SendAsync("tracker.session.s1", new ContractTopicEvent(), CancellationToken.None)
                .ConfigureAwait(false);
            // allowed-delay: re-send interval, bounded by MatchingAsync's own ten-second limit.
            await Task.WhenAny(
                    failed,
                    Task.Delay(
                        TimeSpan.FromMilliseconds(100),
                        TimeProvider.System,
                        CancellationToken.None
                    )
                )
                .ConfigureAwait(false);
        }

        var entry = await failed.ConfigureAwait(false);
        entry.Success.Should().BeFalse();
        entry.Metadata.NotNull()[TraxAuditEntry.SchemaKey].Should().Be("tracker");
    }

    private static ContractSchemaBuilder Sessions(ContractSchemaBuilder contract) =>
        contract
            .FromString(TrackerSessionContract.Sdl)
            .At(Path)
            .Field("Query.server", f => f.Train<ITrackerServerTrain>())
            .Field(
                "Subscription.sessionChanged",
                f => f.Topic<ITrackerSessionTopicTrain>().AnswerWith<ITrackerSessionTrain>()
            );

    /// <summary>A socket to the contract, signed in with <paramref name="apiKey"/>, following a session.</summary>
    private static async Task<WebSocket> SubscribeAsync(
        WebApplication host,
        string apiKey,
        string session
    )
    {
        var client = host.GetTestServer().CreateWebSocketClient();
        client.SubProtocols.Add("graphql-transport-ws");
        var socket = await client
            .ConnectClosingAsync(new Uri("ws://localhost" + Path), CancellationToken.None)
            .ConfigureAwait(false);
        await SendFrameAsync(socket, new { type = "connection_init", payload = new { apiKey } })
            .ConfigureAwait(false);
        var buffer = new byte[4096];
        var ack = await socket.ReceiveAsync(buffer, CancellationToken.None).ConfigureAwait(false);
        Encoding.UTF8.GetString(buffer, 0, ack.Count).Should().Contain("connection_ack");
        await SendFrameAsync(
                socket,
                new
                {
                    id = "1",
                    type = "subscribe",
                    payload = new
                    {
                        query = "subscription Follow { sessionChanged(id: \""
                            + session
                            + "\") { id title } }",
                    },
                }
            )
            .ConfigureAwait(false);
        return socket;
    }

    private static Task SendFrameAsync(WebSocket socket, object frame) =>
        socket.SendAsync(
            Encoding.UTF8.GetBytes(JsonSerializer.Serialize(frame)),
            WebSocketMessageType.Text,
            endOfMessage: true,
            CancellationToken.None
        );

    [Test]
    public async Task A_trax_schema_request_carries_no_schema_name()
    {
        var audited = new AuditedEntries();
        await using var host = await StartAsync(
            Full,
            trains: r => InTheContract(r) || r.ServiceType == typeof(IEchoTrain),
            graphql: g => g.AddAudit<RecordingAuditSink>(o => o.FlushInterval = Flush),
            more: s => s.AddSingleton(audited)
        );

        using var response = await PostToAsync(
            host,
            "/trax/graphql",
            """query Echo { discover { audit { echo(input: { message: "hi" }) { reply } } } }"""
        );

        var entry = await audited.FirstAsync();
        entry.OperationName.Should().Be("Echo");
        entry.Metadata.Should().BeNull();
    }

    [Test]
    public async Task A_socket_refused_at_connection_init_on_a_contract_names_the_contract()
    {
        var audited = new AuditedEntries();
        await using var host = await StartAsync(
                Full,
                trains: r => InTheContract(r) || r.ServiceType == typeof(IEchoTrain),
                graphql: g => g.AddAudit<RecordingAuditSink>(o => o.FlushInterval = Flush),
                more: s => s.AddSingleton(audited)
            )
            .ConfigureAwait(false);
        var client = host.GetTestServer().CreateWebSocketClient();
        client.SubProtocols.Add("graphql-transport-ws");
        using var socket = await client
            .ConnectClosingAsync(new Uri("ws://localhost" + Path), CancellationToken.None)
            .ConfigureAwait(false);

        await socket
            .SendAsync(
                Encoding.UTF8.GetBytes(
                    JsonSerializer.Serialize(
                        new { type = "connection_init", payload = new { apiKey = "not-a-key" } }
                    )
                ),
                WebSocketMessageType.Text,
                endOfMessage: true,
                CancellationToken.None
            )
            .ConfigureAwait(false);

        var entry = await audited.FirstAsync().ConfigureAwait(false);
        entry.ErrorText.Should().StartWith("TRAX_SOCKET_REFUSED");
        entry.Metadata.NotNull()[TraxAuditEntry.SchemaKey].Should().Be("tracker");
    }

    private static readonly TimeSpan Flush = TimeSpan.FromMilliseconds(20);

    /// <summary>The entries the audit writer handed its sink, in order.</summary>
    private sealed class AuditedEntries
    {
        private readonly ConcurrentQueue<TraxAuditEntry> _entries = new();
        private readonly TaskCompletionSource<TraxAuditEntry> _first = new(
            TaskCreationOptions.RunContinuationsAsynchronously
        );

        public IReadOnlyCollection<TraxAuditEntry> Entries => _entries;

        public void Add(TraxAuditEntry entry)
        {
            _entries.Enqueue(entry);
            _first.TrySetResult(entry);
        }

        /// <summary>The first entry, or a timeout if none is written within ten seconds.</summary>
        public Task<TraxAuditEntry> FirstAsync() =>
            _first.Task.WaitAsync(TimeSpan.FromSeconds(10), TimeProvider.System);

        /// <summary>The first entry <paramref name="matches"/> accepts, or a timeout after ten seconds.</summary>
        public async Task<TraxAuditEntry> MatchingAsync(Func<TraxAuditEntry, bool> matches)
        {
            var deadline = TimeProvider.System.GetUtcNow() + TimeSpan.FromSeconds(10);
            while (TimeProvider.System.GetUtcNow() < deadline)
            {
                if (_entries.FirstOrDefault(matches) is { } entry)
                    return entry;
                // allowed-delay: polls the sink between flushes, bounded by the deadline.
                await Task.Delay(Flush, TimeProvider.System, CancellationToken.None)
                    .ConfigureAwait(false);
            }
            throw new TimeoutException("No matching audit entry within ten seconds.");
        }

        /// <summary>
        /// Waits out a few more flush intervals, so an entry written after the first, such as a
        /// duplicate, has reached the sink before the entries are counted.
        /// </summary>
        public Task SettleAsync() =>
            // allowed-delay: past three more flush intervals of the writer.
            Task.Delay(Flush * 3, TimeProvider.System, CancellationToken.None);
    }

    private sealed class RecordingAuditSink(AuditedEntries entries) : ITraxAuditSink
    {
        public Task WriteAsync(IReadOnlyList<TraxAuditEntry> batch, CancellationToken ct)
        {
            foreach (var entry in batch)
                entries.Add(entry);
            return Task.CompletedTask;
        }
    }
}
