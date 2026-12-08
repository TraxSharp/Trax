using System.Security.Claims;
using AwesomeAssertions;
using HotChocolate;
using HotChocolate.Execution;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Trax.Api.GraphQL.Configuration.TraxGraphQLBuilder;
using Trax.Api.GraphQL.Extensions;
using Trax.Api.Services.HealthCheck;
using Trax.Effect.Configuration.TraxBuilder;
using Trax.Effect.Services.EffectRegistry;
using Trax.Mediator.Services.TrainDiscovery;
using Trax.Scheduler.Services.JobSubmitter;
using Trax.Scheduler.Services.Operations;
using Trax.Scheduler.Services.TraxScheduler;

namespace Trax.Api.Tests;

/// <summary>
/// A Trax gate that names only a policy still requires an authenticated caller: the policy can
/// narrow who gets in, never let an unauthenticated one through, whatever the policy accepts. Each
/// gated root is checked with a policy that accepts everyone.
/// </summary>
[TestFixture]
public class AuthorizeDirectivesTests
{
    private const string Open = "OpenPolicy";

    private static readonly ClaimsPrincipal Anonymous = new(new ClaimsIdentity());

    private static readonly ClaimsPrincipal SignedIn = new(
        new ClaimsIdentity([new Claim(ClaimTypes.Name, "someone")], "Test")
    );

    [TestCase("{ operations { __typename } }", "operations")]
    [TestCase("{ discover { policyRows { nodes { id } } } }", "policyRows")]
    [TestCase("{ discover { openRows { nodes { policyField } } } }", "policyField")]
    public async Task A_policy_only_gate_refuses_an_unauthenticated_principal_the_policy_accepts(
        string query,
        string field
    )
    {
        var anonymous = (await ExecuteAsync(query, Anonymous)).ToJson();
        anonymous
            .Should()
            .Contain("\"errors\"", "a policy alone must not admit an unauthenticated caller")
            .And.Contain(field);

        var signedIn = (await ExecuteAsync(query, SignedIn)).ToJson();
        signedIn.Should().NotContain("\"errors\"", "the same policy admits a signed-in caller");
    }

    private static async Task<IExecutionResult> ExecuteAsync(string query, ClaimsPrincipal user)
    {
        var provider = Services().BuildServiceProvider();
        await using (provider.ConfigureAwait(false))
        {
            // One open row, so the extension field under it is resolved and its gate runs.
            var factory = provider.GetRequiredService<IDbContextFactory<PolicyGateDbContext>>();
            var db = await factory.CreateDbContextAsync().ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                db.OpenRows.Add(new OpenRow { Id = 1 });
                await db.SaveChangesAsync().ConfigureAwait(false);
            }

            var executor = await provider
                .GetRequiredService<IRequestExecutorProvider>()
                .GetExecutorAsync("trax")
                .ConfigureAwait(false);
            return await executor
                .ExecuteAsync(
                    OperationRequestBuilder.New().SetDocument(query).SetUser(user).Build()
                )
                .ConfigureAwait(false);
        }
    }

    private static ServiceCollection Services()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthorization(o => o.AddPolicy(Open, p => p.RequireAssertion(_ => true)));
        services.AddSingleton<TraxMarker>();
        var discovery = Substitute.For<ITrainDiscoveryService>();
        discovery.DiscoverTrains().Returns([]);
        services.AddSingleton(discovery);
        services.AddSingleton(Substitute.For<IEffectRegistry>());
        var database = "policy-gate-" + Guid.NewGuid();
        services.AddDbContextFactory<PolicyGateDbContext>(o => o.UseInMemoryDatabase(database));
        services.AddTraxGraphQL(graphql =>
            graphql
                .AddDbContext<PolicyGateDbContext>()
                .AddTypeExtension<PolicyFieldOnOpenRow>()
                .ExposeOperationQueries()
                .GateOperations(policy: Open)
        );

        services.AddScoped(_ => Substitute.For<ITraxHealthService>());
        services.AddScoped(_ => Substitute.For<IOperationsService>());
        services.AddScoped(_ =>
            Substitute.For<Trax.Mediator.Services.TrainExecution.ITrainExecutionService>()
        );
        services.AddScoped(_ => Substitute.For<ITraxScheduler>());
        services.AddScoped(_ => Substitute.For<IJobSubmitter>());
        return services;
    }
}
