using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Trax.Api.DTOs;
using Trax.Api.Extensions;
using Trax.Api.Services.HealthCheck;
using Trax.Mediator.Services.TrainAuthorization;
using Trax.Mediator.Services.TrainDiscovery;

namespace Trax.Api.Tests;

/// <summary>
/// A host's own train authorization and health services survive <c>AddTraxApi</c>, whichever
/// side of it they are registered on.
/// </summary>
[TestFixture]
public class AddTraxApiRegistrationTests
{
    [Test]
    public void A_train_authorization_service_registered_before_AddTraxApi_is_the_one_resolved()
    {
        var services = new ServiceCollection();
        services.AddScoped<ITrainAuthorizationService, StricterAuthorization>();
        services.AddTraxApi();

        ResolveDescriptor<ITrainAuthorizationService>(services)
            .Should()
            .Be(typeof(StricterAuthorization));
    }

    [Test]
    public void A_train_authorization_service_registered_after_AddTraxApi_is_the_one_resolved()
    {
        var services = new ServiceCollection();
        services.AddTraxApi();
        services.AddScoped<ITrainAuthorizationService, StricterAuthorization>();

        ResolveDescriptor<ITrainAuthorizationService>(services)
            .Should()
            .Be(typeof(StricterAuthorization));
    }

    [Test]
    public void AddTraxApi_registers_one_default_train_authorization_service_when_none_is_registered()
    {
        var services = new ServiceCollection();
        services.AddTraxApi();
        services.AddTraxApi();

        services
            .Where(d => d.ServiceType == typeof(ITrainAuthorizationService))
            .Should()
            .ContainSingle()
            .Which.ImplementationType?.Name.Should()
            .Be("TrainAuthorizationService");
    }

    [Test]
    public void A_health_service_registered_before_AddTraxApi_is_the_one_resolved()
    {
        var services = new ServiceCollection();
        services.AddScoped<ITraxHealthService, FixedHealth>();
        services.AddTraxApi();

        ResolveDescriptor<ITraxHealthService>(services).Should().Be(typeof(FixedHealth));
    }

    /// <summary>The implementation of the registration a container would resolve: the last one.</summary>
    private static Type? ResolveDescriptor<T>(IServiceCollection services) =>
        services.LastOrDefault(d => d.ServiceType == typeof(T))?.ImplementationType;

    private sealed class StricterAuthorization : ITrainAuthorizationService
    {
        public Task AuthorizeAsync(
            TrainRegistration registration,
            CancellationToken ct = default
        ) => throw new UnauthorizedAccessException();
    }

    private sealed class FixedHealth : ITraxHealthService
    {
        public Task<HealthStatus> GetHealthAsync(CancellationToken ct = default) =>
            throw new NotSupportedException();
    }
}
