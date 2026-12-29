using Microsoft.Extensions.DependencyInjection;
using Trax.Effect.Configuration.Deploy;
using Trax.Effect.Configuration.TraxEffectBuilder;
using Trax.Effect.Data.InMemory.Extensions;
using Trax.Effect.Extensions;
using Trax.Effect.Provider.Parameter.Extensions;
using Trax.Mediator.Configuration;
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
    private readonly Type _train;
    private readonly Action<IServiceCollection>? _services;
    private readonly List<Action<IServiceCollection>> _after = [];
    private Func<TraxEffectBuilder, TraxEffectBuilder> _effects = effects =>
        effects.UseInMemory().SaveTrainParameters();
    private bool _built;

    internal TrainTestHostBuilder(Type train, Action<IServiceCollection>? services)
    {
        _train = train;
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

    /// <summary>
    /// Builds the container and runs the startup checks a host runs before it serves, so what the host would refuse
    /// to start this refuses too, with the host's message: a chain of the train under test that cannot run, a junction
    /// of it whose dependency is registered nowhere, an <c>[Inject]</c> property the container cannot fill, and the
    /// checks of whatever else the test registers. The other trains of its assembly are not read: the container is
    /// wired for this one, and the host's own start checks them all. The container validates scopes and every registration as it is built, as a Development host's
    /// does, so a singleton that captures a scoped service fails here. A builder builds once.
    /// </summary>
    /// <remarks>
    /// The bus authorizes nothing, and the API host that authorizes registers its own
    /// <c>ITrainAuthorizationService</c>, so a <c>[TraxAuthorize]</c> train runs here with no API registered; the
    /// mediator is added with <c>AllowMissingAuthorizationService()</c>. A test that registers an authorization service
    /// gets it enforced as usual.
    /// </remarks>
    /// <exception cref="InvalidOperationException">It was built already.</exception>
    /// <exception cref="AggregateException">A registration cannot be built, or captures a shorter-lived one.</exception>
    /// <exception cref="Trax.Core.Exceptions.TrainException">A train's chain cannot run.</exception>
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
        services.AddTrax(trax =>
            trax.AddEffects(_effects)
                .AddMediator(mediator =>
                    mediator.ScanAssemblies(_train.Assembly).AllowMissingAuthorizationService()
                )
        );
        foreach (var after in _after)
            after(services);
        var provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true }
        );
        // The container is wired for the train under test, so the chain check reads its chain and not those of the
        // other trains in its assembly, which the host's own start, or --trax-check, reads.
        provider.GetRequiredService<MediatorConfiguration>().ChainVerificationOnly =
            new HashSet<Type> { _train };
        try
        {
            // The checks only read the registrations and the trains' types; none of them waits on anything.
            TraxCheck.RunAsync(provider).GetAwaiter().GetResult();
        }
        catch
        {
            // Asynchronously, as the host disposes, since a service may be disposable only that way.
            provider.DisposeAsync().AsTask().GetAwaiter().GetResult();
            throw;
        }
        return new TrainTestHost(provider);
    }
}
