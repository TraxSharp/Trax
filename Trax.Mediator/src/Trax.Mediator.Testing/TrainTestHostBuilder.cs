using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Trax.Effect.Configuration.TraxEffectBuilder;
using Trax.Effect.Data.InMemory.Extensions;
using Trax.Effect.Extensions;
using Trax.Effect.Provider.Parameter.Extensions;
using Trax.Mediator.Extensions;

namespace Trax.Mediator.Testing;

/// <summary>
/// What <see cref="TrainTestHost.For{TTrain}"/> builds, set up before <see cref="Build"/>. Registrations happen in this
/// order: logging, the test's registrations, Trax, then each <see cref="Configure"/> in the order it was called, so a
/// configuration replaces what Trax registered.
/// </summary>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/testing/mediator-testing">SDK reference</seealso>
public sealed class TrainTestHostBuilder
{
    private readonly Assembly _trains;
    private readonly Action<IServiceCollection>? _services;
    private readonly List<Action<IServiceCollection>> _after = [];
    private Func<TraxEffectBuilder, TraxEffectBuilder> _effects = effects =>
        effects.UseInMemory().SaveTrainParameters();
    private bool _built;

    internal TrainTestHostBuilder(Assembly trains, Action<IServiceCollection>? services)
    {
        _trains = trains;
        _services = services;
    }

    /// <summary>
    /// Replaces the effects, in-memory data with each run's input and output saved by default. The data provider is
    /// the test's to choose then, as in <c>AddEffects</c>.
    /// </summary>
    /// <param name="effects">Configures the effects, as <c>AddEffects</c> takes them.</param>
    public TrainTestHostBuilder Effects(Func<TraxEffectBuilder, TraxEffectBuilder> effects)
    {
        ArgumentNullException.ThrowIfNull(effects);
        _effects = effects;
        return this;
    }

    /// <summary>Registers more after Trax, so a registration here wins over one Trax made.</summary>
    /// <param name="services">The registrations.</param>
    public TrainTestHostBuilder Configure(Action<IServiceCollection> services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _after.Add(services);
        return this;
    }

    /// <summary>Builds the container. A builder builds once.</summary>
    /// <exception cref="InvalidOperationException">It was built already.</exception>
    public TrainTestHost Build()
    {
        if (_built)
            throw new InvalidOperationException(
                "This TrainTestHostBuilder was built already: start another with TrainTestHost.For."
            );
        _built = true;
        var services = new ServiceCollection();
        services.AddLogging();
        _services?.Invoke(services);
        services.AddTrax(trax => trax.AddEffects(_effects).AddMediator(_trains));
        foreach (var after in _after)
            after(services);
        return new TrainTestHost(services.BuildServiceProvider());
    }
}
