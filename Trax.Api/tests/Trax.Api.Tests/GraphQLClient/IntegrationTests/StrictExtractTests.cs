using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Trax.Api.GraphQL.Client;
using Trax.Api.Tests.GraphQLClient.Fixtures;
using Trax.Api.Tests.GraphQLClient.IntegrationTests.Fakes;
using Trax.Core.Extensions;

namespace Trax.Api.Tests.GraphQLClient.IntegrationTests;

/// <summary>
/// Strict-extract is the kernel's answer to "I added a field to the query but forgot to add
/// it to the POCO." Every test here would let a real drift bug ship if deleted: silent
/// behavior under Lenient is desired, a logged warning under WarnOnDrift is the production
/// signal, and an exception under ThrowOnDrift is the dev/test signal.
/// </summary>
[Obsolete(
    "Covers the client AddTraxGraphQLClient registers, which is obsolete in favour of Trax.Client; these tests go "
        + "with it at the next major."
)]
[TestFixture]
public class StrictExtractTests
{
    private GraphQLTestServerFixture? _fixture;

    [SetUp]
    public void SetUp() => _fixture = new GraphQLTestServerFixture();

    [TearDown]
    public void TearDown() => _fixture?.Dispose();

    private IGraphQLClientExecutor BuildExecutor(
        ResponseStrictness strictness,
        CapturedLogger? logger = null
    )
    {
        var services = new ServiceCollection();
        services
            .AddTraxGraphQLClient(_fixture.NotNull().BaseAddress)
            .ConfigureHttpClient(_fixture.NotNull().CreateHttpClient())
            .WithStrictness(strictness);
        if (logger is not null)
        {
            services.AddLogging(logging => logging.AddProvider(logger));
        }
        var sp = services.BuildServiceProvider();
        return sp.GetRequiredService<IGraphQLClientExecutor>();
    }

    [Test]
    public async Task Lenient_PocoMissingResponseField_SucceedsSilently()
    {
        var executor = BuildExecutor(ResponseStrictness.Lenient);

        // PlayerNameOnly POCO has Id + Name; query selects id, name, level. `level` is extra
        // in the response. Lenient must ignore it.
        var result = await executor.Run(new GetPlayerNameOnlyRequest { Id = "player-1" });

        result.Id.Should().Be("player-1");
        result.Name.Should().Be("Aragorn");
    }

    [Test]
    public async Task ThrowOnDrift_PocoMissingResponseField_ThrowsShapeException()
    {
        var executor = BuildExecutor(ResponseStrictness.ThrowOnDrift);

        var act = async () =>
            await executor
                .Run(new GetPlayerNameOnlyRequest { Id = "player-1" })
                .ConfigureAwait(false);

        var ex = await act.Should().ThrowAsync<GraphQLResponseShapeException>();
        ex.Which.ExtraJsonFields.Should().Contain("level");
        ex.Which.TargetType.Should().Be(typeof(PlayerNameOnly));
    }

    [Test]
    public async Task WarnOnDrift_PocoMissingResponseField_LogsWarningButReturnsValue()
    {
        var captured = new CapturedLogger();
        var executor = BuildExecutor(ResponseStrictness.WarnOnDrift, captured);

        var result = await executor.Run(new GetPlayerNameOnlyRequest { Id = "player-1" });

        result.Name.Should().Be("Aragorn");
        captured
            .Entries.Should()
            .ContainSingle(e =>
                e.Level == LogLevel.Warning
                && e.Message.Contains("drift")
                && e.Message.Contains("level")
            );
    }

    [Test]
    public async Task ThrowOnDrift_PocoMatchesResponse_DoesNotThrow()
    {
        var executor = BuildExecutor(ResponseStrictness.ThrowOnDrift);

        // GetPlayerByRawStringRequest's POCO matches the query exactly; no drift.
        var result = await executor.Run(new GetPlayerByRawStringRequest { Id = "player-1" });

        result.Name.Should().Be("Aragorn");
    }

    [Test]
    public async Task DefaultExtractor_RawStringRequest_MultipleRootFields_KeepsFullEnvelope()
    {
        // Real-world case: a hand-written query selects two siblings under data.
        // The default UnwrapDataElement must NOT unwrap when there's more than one
        // top-level property — the consumer's POCO has both fields and needs the whole
        // envelope. Without this test, a regression that unconditionally returned the
        // first property would silently drop the second field from every multi-root query.
        var executor = BuildExecutor(ResponseStrictness.Lenient);

        var result = await executor.Run(new TwoRootsRequest { Id = "player-1" });

        result.AllItems.Should().HaveCount(3);
        result.Player.Should().NotBeNull();
        result.Player.NotNull().Id.Should().Be("player-1");
        result.Player.Name.Should().Be("Aragorn");
    }

    [Test]
    public async Task DefaultExtractor_RawStringRequest_NullLeaf_ReturnsDefault()
    {
        // The default Extract on IGraphQLClientRequest<T> short-circuits when the unwrapped
        // element is JSON null, returning default(T) instead of throwing. Without this branch,
        // any raw-string request against a nullable schema field would throw on a legitimate
        // null response. Typed requests can't exercise this path because they override
        // UnwrapDataElement — only raw-string consumers hit the interface's default.
        var executor = BuildExecutor(ResponseStrictness.Lenient);

        var result = await executor.Run(new GetPlayerOrNullRequest { Id = "no-such-player" });

        result.Should().BeNull();
    }

    [Test]
    public async Task ThrowOnDrift_NestedPathTypedRequest_NavigatesBeforeChecking()
    {
        // Critical regression test for the path-aware executor refactor. If the executor's
        // pre-validation unwrap doesn't walk the Path, the shape validator is handed the
        // `discover` envelope (whose fields are "netsuite", "players") instead of the
        // leaf Player object, and would report drift against TypedPlayerProfile's fields.
        // No throw == navigation worked.
        var executor = BuildExecutor(ResponseStrictness.ThrowOnDrift);

        var result = await executor.Run(new GetNestedCustomerByEmailRequest { Email = "Aragorn" });

        result.Should().NotBeNull();
        result.NotNull().Id.Should().Be("player-1");
    }

    // Keeps what is written under the executor's category, the one ILogger<GraphQLClientExecutor> writes to.
    private sealed class CapturedLogger : ILogger, ILoggerProvider
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) =>
            string.Equals(
                categoryName,
                "Trax.Api.GraphQL.Client.GraphQLClientExecutor",
                StringComparison.Ordinal
            )
                ? this
                : NullLogger.Instance;

        public void Dispose() { }

        public IDisposable BeginScope<TState>(TState state)
            where TState : notnull => NullScope.Instance;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        ) => Entries.Add((logLevel, formatter(state, exception)));

        private sealed class NullScope : IDisposable
        {
            public static readonly NullScope Instance = new();

            public void Dispose() { }
        }
    }
}
