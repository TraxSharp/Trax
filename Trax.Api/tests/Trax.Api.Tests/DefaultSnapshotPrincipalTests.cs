using AwesomeAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Trax.Api.Auth;
using Trax.Api.GraphQL.Extensions;
using Trax.Api.Services.HealthCheck;
using Trax.Effect.Configuration.TraxBuilder;
using Trax.Effect.Services.EffectRegistry;
using Trax.Mediator.Services.TrainDiscovery;
using Trax.Scheduler.Services.TraxScheduler;
using Trax.StateMachine.Persistence;

namespace Trax.Api.Tests;

/// <summary>
/// <c>AddTraxGraphQL</c> registers the <see cref="ISnapshotPrincipal"/> machines read when the host
/// registers none: the request's principal id, or null for an anonymous request. A host's own wins
/// whether it is registered before or after.
/// </summary>
[TestFixture]
public class DefaultSnapshotPrincipalTests
{
    [Test]
    public async Task With_none_registered_machines_read_the_requests_principal()
    {
        var accessor = Substitute.For<IHttpContextAccessor>();
        var services = Services(accessor);
        services.AddTraxGraphQL(graphql =>
            graphql.ExposeOperationQueries().AllowAnonymousOperations()
        );
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var principal = scope.ServiceProvider.GetRequiredService<ISnapshotPrincipal>();

        accessor.HttpContext.Returns(
            new DefaultHttpContext
            {
                User = new TraxPrincipal(
                    Id: "ada",
                    DisplayName: "Ada",
                    Roles: []
                ).ToClaimsPrincipal("TraxJwt"),
            }
        );
        principal.CurrentUserKey.Should().Be("TraxJwt:ada");

        accessor.HttpContext.Returns(new DefaultHttpContext());
        principal.CurrentUserKey.Should().BeNull("an anonymous request has no instances");

        accessor.HttpContext.Returns((HttpContext?)null);
        principal.CurrentUserKey.Should().BeNull();
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task A_hosts_own_principal_wins_in_either_order(bool before)
    {
        var services = Services(Substitute.For<IHttpContextAccessor>());
        if (before)
            services.AddScoped<ISnapshotPrincipal, FixedPrincipal>();
        services.AddTraxGraphQL(graphql =>
            graphql.ExposeOperationQueries().AllowAnonymousOperations()
        );
        if (!before)
            services.AddScoped<ISnapshotPrincipal, FixedPrincipal>();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();

        scope
            .ServiceProvider.GetRequiredService<ISnapshotPrincipal>()
            .Should()
            .BeOfType<FixedPrincipal>();
    }

    private static ServiceCollection Services(IHttpContextAccessor accessor)
    {
        var services = new ServiceCollection();
        services.AddSingleton<TraxMarker>();
        services.AddLogging();
        services.AddSingleton(accessor);
        services.AddSingleton(Substitute.For<ITrainDiscoveryService>());
        services.AddSingleton(Substitute.For<IEffectRegistry>());
        services.AddSingleton(Substitute.For<ITraxScheduler>());
        services.AddSingleton(Substitute.For<ITraxHealthService>());
        return services;
    }

    private sealed class FixedPrincipal : ISnapshotPrincipal
    {
        public string? CurrentUserKey => "fixed";
    }
}
