using Microsoft.Extensions.DependencyInjection;
using Trax.Mediator.Services.TrainBus;

namespace Trax.Mediator.Testing;

/// <summary>
/// A container for testing trains, built in one statement: the test's own registrations, Trax with in-memory effects
/// that save each run's input and output, and the mediator over the assembly of the train under test.
/// <code>
/// await using var host = TrainTestHost.For&lt;IPlaceOrderTrain&gt;(s => s.AddShopfront(connection)).Build();
/// var output = await host.Bus.RunAsync&lt;PlaceOrderOutput&gt;(input);
/// </code>
/// A caller is added with <c>As(user, roles)</c> from Trax.Api.GraphQL.Testing, which signs no token and registers the
/// caller the way an authenticated request gives it.
/// </summary>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/testing/mediator-testing">SDK reference</seealso>
public sealed class TrainTestHost : IAsyncDisposable
{
    private readonly ServiceProvider _provider;

    internal TrainTestHost(ServiceProvider provider) => _provider = provider;

    /// <summary>The container, for anything the test reads besides the bus.</summary>
    public IServiceProvider Services => _provider;

    /// <summary>The train bus, which runs the train registered for an input's type.</summary>
    public ITrainBus Bus => _provider.GetRequiredService<ITrainBus>();

    /// <summary>
    /// Starts a host for <typeparamref name="TTrain"/>, the train's interface: the mediator discovers the trains of its
    /// assembly. <paramref name="services"/> registers what the trains need, before Trax is added.
    /// </summary>
    /// <typeparam name="TTrain">The train under test, by its interface.</typeparam>
    /// <param name="services">The test's registrations: the app's own extension, fakes in place of real services.</param>
    public static TrainTestHostBuilder For<TTrain>(Action<IServiceCollection>? services = null)
        where TTrain : class => new(typeof(TTrain).Assembly, services);

    /// <summary>Disposes the container and every service it built.</summary>
    public ValueTask DisposeAsync() => _provider.DisposeAsync();
}
