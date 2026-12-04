using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using HotChocolate.Execution.Configuration;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using Trax.Api.GraphQL.Extensions;
using Trax.Api.Services.HealthCheck;
using Trax.Core.Exceptions;
using Trax.Effect.Configuration.TraxBuilder;
using Trax.Effect.Services.EffectRegistry;
using Trax.Mediator.Services.TrainDiscovery;
using Trax.Scheduler.Services.TraxScheduler;

namespace Trax.Api.Tests;

/// <summary>
/// Every schema Trax builds gets the protections the trax schema has, not only the trax schema.
/// A second schema served beside it is held to the builder's depth limit, its introspection
/// decision, its error filter, its operation cap, its GET rule and its socket origins.
/// </summary>
/// <remarks>
/// Each case is one HotChocolate's own defaults do not cover: a non-cyclic query 17 levels deep,
/// a host that refuses introspection in Development, a train exception whose message is not the
/// caller's to read, 51 operations in one request, a GET, and a socket from a foreign origin.
/// </remarks>
[TestFixture]
public class ContractSchemaHardeningTests
{
    private const string Path = "/second/graphql";

    private const string SchemaName = "second";

    private const int Levels = 17;

    private const string Secret = "metadata 4411 of acme.Widgets.IRestockTrain";

    [Test]
    public async Task A_query_past_the_depth_limit_is_refused()
    {
        await using var app = await StartAsync();

        var query = new StringBuilder("{ l1 { ");
        for (var level = 2; level <= Levels; level++)
            query.Append("next { ");
        query.Append("name");
        query.Append(string.Concat(Enumerable.Repeat(" }", Levels))).Append(" }");

        var body = await PostAsync(app, query.ToString());

        body.Should()
            .NotContain(
                "\"data\":{\"l1\"",
                "the builder's depth limit (15) applies to this schema"
            );
    }

    [Test]
    public async Task Introspection_follows_the_builders_decision()
    {
        await using var app = await StartAsync();

        var body = await PostAsync(app, "{ __schema { queryType { name } } }");

        body.Should()
            .Contain(
                "HC0046",
                "AllowIntrospection(_ => false) refuses introspection on every Trax-built schema"
            );
    }

    [Test]
    public async Task A_train_exceptions_inner_detail_is_not_shown()
    {
        await using var app = await StartAsync();

        var body = await PostAsync(app, "{ boom }");

        body.Should().Contain("TRAX_TRAIN_ERROR", "the Trax error filter maps the exception");
        body.Should().NotContain(Secret, "a TrainException subclass's message is not the caller's");
    }

    [Test]
    public async Task More_operations_than_the_cap_are_refused()
    {
        await using var app = await StartAsync();

        var aliases = Enumerable
            .Range(0, 51)
            .Select(i => "p" + i.ToString(CultureInfo.InvariantCulture) + ": ping");
        var body = await PostAsync(app, "{ " + string.Join(' ', aliases) + " }");

        body.Should().NotContain("\"p50\"", "the per-request operation cap (50) applies");
    }

    [Test]
    public async Task A_GET_query_is_refused()
    {
        await using var app = await StartAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, Path + "?query=%7Bping%7D");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Add("GraphQL-preflight", "1");

        using var response = await app.GetTestClient()
            .SendAsync(request, CancellationToken.None)
            .ConfigureAwait(false);

        (await response.Content.ReadAsStringAsync(CancellationToken.None).ConfigureAwait(false))
            .Should()
            .NotContain("pong", "GET is off unless the host opts in, on every Trax-built schema");
    }

    [Test]
    public async Task A_socket_from_a_foreign_origin_is_refused()
    {
        await using var app = await StartAsync();
        var client = app.GetTestServer().CreateWebSocketClient();
        client.SubProtocols.Add("graphql-transport-ws");
        client.ConfigureRequest = r => r.Headers["Origin"] = "https://unlisted.example";

        string outcome;
        try
        {
            using var ws = await client
                .ConnectAsync(new Uri("ws://localhost" + Path), CancellationToken.None)
                .ConfigureAwait(false);
            outcome = ws.State.ToString();
        }
        catch (InvalidOperationException ex)
            when (ex.Message.Contains("status code", StringComparison.Ordinal))
        {
            outcome = ex.Message[(ex.Message.LastIndexOf(' ') + 1)..];
        }

        outcome.Should().Be("403", "a socket is accepted only from origins the host serves");
    }

    [Test]
    public async Task A_query_within_the_limits_is_answered()
    {
        await using var app = await StartAsync();

        var body = await PostAsync(app, "{ ping l1 { name next { name } } }");

        body.Should().Contain("\"ping\":\"pong\"").And.Contain("\"name\":\"L2\"");
    }

    private static async Task<WebApplication> StartAsync()
    {
        var builder = WebApplication.CreateBuilder(
            new WebApplicationOptions { EnvironmentName = Environments.Development }
        );
        builder.WebHost.UseTestServer();
        builder.Host.UseDefaultServiceProvider(o => o.ValidateOnBuild = false);
        var services = builder.Services;
        services.AddLogging();
        services.AddRouting();
        services.AddSingleton<TraxMarker>();
        services.AddSingleton(Substitute.For<ITrainDiscoveryService>());
        services.AddSingleton(Substitute.For<IEffectRegistry>());
        services.AddSingleton(Substitute.For<ITraxScheduler>());
        services.AddSingleton(Substitute.For<ITraxHealthService>());
        services.AddDbContext<OrderTestDbContext>(o =>
            o.UseInMemoryDatabase("ContractHardening_" + Guid.NewGuid())
        );
        services.AddTraxGraphQL(g =>
            g.AddDbContext<OrderTestDbContext>()
                .AllowIntrospection(_ => false)
                .AddBuiltSchema(SchemaName, Path, (_, schema) => Describe(schema))
        );

        var app = builder.Build();
        app.UseRouting();
        app.UseTraxGraphQL();
        await app.StartAsync(cancellationToken: CancellationToken.None).ConfigureAwait(false);
        return app;
    }

    /// <summary>The second schema: a chain of 17 distinct types, a ping and a throwing field.</summary>
    private static void Describe(IRequestExecutorBuilder schema)
    {
        var sdl = new StringBuilder("type Query { l1: L1! boom: String ping: String! }\n");
        for (var level = 1; level <= Levels; level++)
        {
            var next =
                level < Levels
                    ? " next: L" + (level + 1).ToString(CultureInfo.InvariantCulture) + "!"
                    : "";
            sdl.Append(CultureInfo.InvariantCulture, $"type L{level} {{ name: String!{next} }}\n");
        }

        schema
            .AddDocumentFromString(sdl.ToString())
            .AddResolver("Query", "l1", _ => new Level(1))
            .AddResolver("Query", "ping", _ => "pong")
            .AddResolver(
                "Query",
                "boom",
                Func<HotChocolate.Resolvers.IResolverContext, object?> (_) =>
                    throw new RestockFailedException(Secret)
            );
        for (var level = 1; level <= Levels; level++)
        {
            var type = "L" + level.ToString(CultureInfo.InvariantCulture);
            schema.AddResolver(
                type,
                "name",
                ctx => "L" + ctx.Parent<Level>().Depth.ToString(CultureInfo.InvariantCulture)
            );
            if (level < Levels)
                schema.AddResolver(type, "next", ctx => new Level(ctx.Parent<Level>().Depth + 1));
        }
    }

    private static async Task<string> PostAsync(WebApplication app, string query)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Path)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(new { query }),
                Encoding.UTF8,
                "application/json"
            ),
        };
        using var response = await app.GetTestClient()
            .SendAsync(request, CancellationToken.None)
            .ConfigureAwait(false);
        return await response
            .Content.ReadAsStringAsync(CancellationToken.None)
            .ConfigureAwait(false);
    }

    private sealed record Level(int Depth);

    /// <summary>A train exception whose message names how the host is built.</summary>
    private sealed class RestockFailedException(string message) : TrainException(message);
}
