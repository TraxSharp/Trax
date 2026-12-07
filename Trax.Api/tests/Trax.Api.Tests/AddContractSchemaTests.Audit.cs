using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Trax.Api.GraphQL.Audit;
using Trax.Api.Tests.AuthE2E;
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
        audited.Entries.Should().ContainSingle();
    }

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
