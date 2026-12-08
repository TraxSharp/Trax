using AwesomeAssertions;
using HotChocolate;
using HotChocolate.Execution;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Trax.Api.GraphQL.Contracts;
using Trax.Api.GraphQL.PersistedOperations.Extensions;
using Trax.Api.Tests.AuthE2E;
using Trax.Api.Tests.Contracts;
using Trax.Effect.Data.Services.IDataContextFactory;

namespace Trax.Api.Tests;

/// <summary>
/// A contract's client usually belongs to another party and sends its documents as text. On a
/// host that requires persisted operations, a contract that calls <c>AllowInlineOperations()</c>
/// runs them; the trax schema and every other contract keep the host's rule.
/// </summary>
public partial class AddContractSchemaTests
{
    private const string OtherPath = "/other/graphql";

    private const string Required = "PERSISTED_OPERATION_REQUIRED";

    [Test]
    public async Task A_contract_that_allows_inline_operations_runs_them_on_a_persisted_only_host()
    {
        // Built, not started: the store registers machine documents at startup, which needs a
        // database. Enforcement runs in the execution pipeline, so an in-process request gets the
        // decision an HTTP one does.
        await using var host = Build(
            c => Full(c).AllowInlineOperations(),
            trains: r => InTheContract(r) || r.ServiceType == typeof(IEchoTrain),
            graphql: g =>
                g.AddContractSchema(
                        "other",
                        c =>
                            c.FromString(TrackerContract.Sdl)
                                .At(OtherPath)
                                .Field("Query.server", f => f.Train<ITrackerServerTrain>())
                                .Field("Query.item", f => f.Train<ITrackerItemTrain>())
                                .Field(
                                    "Mutation.fileWork",
                                    f =>
                                        f.Train<ITrackerFileWorkTrain>()
                                            .Idempotent("input.idempotencyKey")
                                )
                    )
                    .UsePersistedOperations(po => po.SingleNode().RequirePersisted(require: true)),
            // The store reads through the Trax data context; an inline document never opens it.
            more: s => s.AddSingleton(Substitute.For<IDataContextProviderFactory>())
        );

        var tracker = await RunAsync(host, "tracker", "{ server { name } }");
        tracker.Should().Contain("Widgets").And.NotContain(Required);
        (await RunAsync(host, "other", "{ server { name } }"))
            .Should()
            .Contain(Required, "a contract that did not opt in keeps the host's rule");
        (await RunAsync(host, "trax", "{ discover { __typename } }"))
            .Should()
            .Contain(Required, "the trax schema keeps the host's rule");
    }

    private static async Task<string> RunAsync(WebApplication host, string schema, string query)
    {
        var executor = await host
            .Services.GetRequiredService<IRequestExecutorProvider>()
            .GetExecutorAsync(schema, CancellationToken.None)
            .ConfigureAwait(false);
        var result = await executor
            .ExecuteAsync(query, cancellationToken: CancellationToken.None)
            .ConfigureAwait(false);
        return result.ExpectOperationResult().ToJson();
    }
}
