using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Trax.Core.Exceptions;
using Trax.Effect.Configuration.TraxBuilder;
using Trax.Effect.Data.Services.EnqueueContext;
using Trax.Effect.Data.Services.IDataContextFactory;
using Trax.Effect.Data.Services.WorkQueuePromotion;
using Trax.Effect.Extensions;
using Trax.Effect.Services.ServiceTrain;
using Trax.Mediator.Configuration;
using Trax.Mediator.Services.ConcurrencyLimiter;
using Trax.Mediator.Services.Principal;
using Trax.Mediator.Services.RunExecutor;
using Trax.Mediator.Services.TrainAuthorization;
using Trax.Mediator.Services.TrainBus;
using Trax.Mediator.Services.TrainDiscovery;
using Trax.Mediator.Services.TrainExecution;
using Trax.Mediator.Services.TrainRegistry;
using Trax.Mediator.Services.TrustedExecution;

namespace Trax.Mediator.Extensions;

/// <summary>
/// Provides extension methods for configuring Trax.Mediator services in the dependency injection container.
/// </summary>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/configuration/add-mediator">SDK reference</seealso>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/mediator-api/add-service-train-bus">SDK reference</seealso>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/mediator-api/add-mediator">SDK reference</seealso>
public static class ServiceExtensions
{
    /// <summary>
    /// Registers all effect trains found in the specified assemblies with the dependency injection container.
    /// </summary>
    /// <remarks>
    /// Each train is registered under its own interface, the one deriving from
    /// <c>IServiceTrain&lt;TIn, TOut&gt;</c>, or under the closed <c>IServiceTrain&lt;TIn, TOut&gt;</c>
    /// when it has none. Other interfaces it or a base class implements are not considered.
    /// </remarks>
    /// <exception cref="TrainException">
    /// A train implements two train interfaces neither of which extends the other.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="serviceLifetime"/> is Singleton: a train instance is one run.
    /// </exception>
    public static IServiceCollection RegisterServiceTrains(
        this IServiceCollection services,
        ServiceLifetime serviceLifetime = ServiceLifetime.Transient,
        params Assembly[] assemblies
    )
    {
        RefuseSingletonTrainLifetime(
            serviceLifetime,
            nameof(serviceLifetime),
            nameof(RegisterServiceTrains)
        );

        var trainType = typeof(IServiceTrain<,>);

        var types = new List<(Type, Type)>();
        foreach (var assembly in assemblies)
        {
            var trainTypes = assembly
                .GetTypes()
                .Where(x =>
                    x.IsClass
                    && !x.IsAbstract
                    && Trax.StateMachine.Persistence.Decisions.DecideTrainRegistration.Scanned(
                        x,
                        services
                    )
                    && x.GetInterfaces()
                        .Where(y => y.IsGenericType)
                        .Select(y => y.GetGenericTypeDefinition())
                        .Contains(trainType)
                )
                .Select(type => (TrainServiceType.Select(type), type));

            types.AddRange(trainTypes);
        }

        foreach (var (typeInterface, typeImplementation) in types)
        {
            switch (serviceLifetime)
            {
                case ServiceLifetime.Scoped:
                    services.AddScopedTraxRoute(typeInterface, typeImplementation);
                    break;
                case ServiceLifetime.Transient:
                    services.AddTransientTraxRoute(typeInterface, typeImplementation);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(
                        nameof(serviceLifetime),
                        serviceLifetime,
                        message: null
                    );
            }
        }

        return services;
    }

    /// <summary>
    /// Adds the Trax mediator system (train bus, registry, discovery, and assembly scanning).
    /// </summary>
    /// <param name="builder">The builder after effects have been configured</param>
    /// <param name="configure">
    /// A function that configures the mediator builder. Return the builder from the last chained call.
    /// </param>
    /// <returns>A <see cref="TraxBuilderWithMediator"/> that enables chaining <c>AddScheduler()</c>.</returns>
    public static TraxBuilderWithMediator AddMediator(
        this TraxBuilderWithEffects builder,
        Func<TraxMediatorBuilder, TraxMediatorBuilder> configure
    )
    {
        var mediatorBuilder = new TraxMediatorBuilder(builder);
        configure(mediatorBuilder);

        // Merge assemblies contributed by earlier subsystems (e.g. AddStateMachines adds its generic
        // mutations' assembly) so the host never names them. The fluent chain runs those subsystems on
        // TraxBuilderWithEffects, before AddMediator, so the list is fully populated here.
        if (builder.Root.ContributedMediatorAssemblies.Count > 0)
            mediatorBuilder.ScanAssemblies([.. builder.Root.ContributedMediatorAssemblies]);
        builder.Root.MediatorConfigured = true;

        var configuration = mediatorBuilder.Build();

        builder.ServiceCollection.AddSingleton(configuration);

        // A checkpoint's state is held to the cap a requeue's stored input is held to, so a run
        // that can be repeated can be resumed under the same bound (Trax.Docs/adr/0047).
        builder.ServiceCollection.Replace(
            ServiceDescriptor.Singleton(
                new Trax.Effect.Services.Checkpoints.CheckpointOptions
                {
                    MaxStateBytes = (int)
                        Math.Min(
                            (long)configuration.MaxInputJsonBytes
                                * Services.TrainExecution.TrainInputReader.StoredInputGrowthFactor,
                            int.MaxValue
                        ),
                }
            )
        );
        // Effects are configured before AddMediator, so whether a data provider was chosen is
        // settled here (mediator/0006).
        AddServiceTrainBusCore(
            builder.ServiceCollection,
            configuration.TrainLifetime,
            configuration.Assemblies,
            withRunRecording: builder.HasDataProvider
        );

        return new TraxBuilderWithMediator(builder);
    }

    /// <summary>
    /// Adds the Trax mediator system, scanning the specified assemblies for train implementations.
    /// </summary>
    /// <param name="builder">The builder after effects have been configured</param>
    /// <param name="assemblies">Assemblies to scan for IServiceTrain implementations</param>
    /// <returns>A <see cref="TraxBuilderWithMediator"/> that enables chaining <c>AddScheduler()</c>.</returns>
    public static TraxBuilderWithMediator AddMediator(
        this TraxBuilderWithEffects builder,
        params Assembly[] assemblies
    )
    {
        return builder.AddMediator(mediator => mediator.ScanAssemblies(assemblies));
    }

    /// <summary>
    /// Registers a hosted service ahead of everything already in the collection, so it starts
    /// before any hosted service the host registered before calling into Trax.
    /// </summary>
    /// <remarks>
    /// .NET starts hosted services in registration order, and <c>AddMediator</c> runs wherever the
    /// host happens to call it. A worker registered first therefore began claiming and running work
    /// before the chain check had refused the host: the host was then disposed under those runs,
    /// leaving their rows <c>InProgress</c> and holding their subjects.
    /// <para>
    /// Order alone does not settle it. Under <c>HostOptions.ServicesStartConcurrently</c> every
    /// <c>StartAsync</c> begins at once, so the gates are <see cref="IHostedLifecycleService"/>s
    /// and check in <c>StartingAsync</c>, which the host finishes for every service before it calls
    /// any <c>StartAsync</c>, concurrent or not. Prepending still puts them first among the
    /// <c>StartingAsync</c> calls of the services the host registered earlier, so a host that starts
    /// its services one after another stops at the gate before starting anyone else's lifecycle
    /// hook. A startup gate that only sometimes runs first is not a gate.
    /// </para>
    /// </remarks>
    private static IServiceCollection PrependHostedService<THostedService>(
        this IServiceCollection services
    )
        where THostedService : class, IHostedService
    {
        services.Insert(0, ServiceDescriptor.Singleton<IHostedService, THostedService>());

        return services;
    }

    /// <summary>
    /// Registers pre-scanned train types with the DI container. Used internally by
    /// <see cref="AddServiceTrainBus"/> to avoid a second assembly scan.
    /// </summary>
    internal static IServiceCollection RegisterServiceTrains(
        this IServiceCollection services,
        IReadOnlyList<(Type ServiceType, Type ImplementationType)> trains,
        ServiceLifetime serviceLifetime
    )
    {
        RefuseSingletonTrainLifetime(
            serviceLifetime,
            nameof(serviceLifetime),
            nameof(RegisterServiceTrains)
        );

        foreach (var (serviceType, implementationType) in trains)
        {
            switch (serviceLifetime)
            {
                case ServiceLifetime.Scoped:
                    services.AddScopedTraxRoute(serviceType, implementationType);
                    break;
                case ServiceLifetime.Transient:
                    services.AddTransientTraxRoute(serviceType, implementationType);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(
                        nameof(serviceLifetime),
                        serviceLifetime,
                        message: null
                    );
            }
        }

        return services;
    }

    /// <summary>
    /// Refuses a singleton lifetime for discovered trains, naming the setting that asked for it.
    /// </summary>
    /// <remarks>
    /// Trax.Effect refuses a singleton service train too, but its message names the train, not the
    /// mediator setting that chose the lifetime for every discovered train. A train instance carries
    /// the state of the run in progress, so one instance shared by the process would mix concurrent
    /// runs together.
    /// </remarks>
    internal static void RefuseSingletonTrainLifetime(
        ServiceLifetime lifetime,
        string parameterName,
        string setting
    )
    {
        if (lifetime == ServiceLifetime.Singleton)
            throw new ArgumentException(
                $"{setting} cannot register trains as singletons. A train instance carries the state of the run in progress, so one instance shared by the process would mix concurrent runs together. Use ServiceLifetime.Transient (the default) or ServiceLifetime.Scoped.",
                parameterName
            );
    }

    /// <summary>
    /// Registers what <see cref="AddMediator(TraxBuilderWithEffects, Func{TraxMediatorBuilder, TraxMediatorBuilder})"/>
    /// registers: the train bus, registry, discovery, execution service, concurrency limiter,
    /// trusted scope, the startup checks, and every train found in <paramref name="assemblies"/>.
    /// </summary>
    /// <remarks>
    /// Prefer <c>AddMediator</c>, which also takes the mediator's settings. Called on its own, this
    /// registers a <see cref="MediatorConfiguration"/> with the defaults (authorization required,
    /// chains verified, no concurrency limits) when none is registered yet, so the host it builds
    /// can start. A <see cref="MediatorConfiguration"/> already registered, as <c>AddMediator</c>
    /// registers one, is kept. Effects must still be configured with <c>AddTrax</c>.
    /// </remarks>
    /// <exception cref="ArgumentException">
    /// <paramref name="serviceTrainLifetime"/> is Singleton: a train instance is one run.
    /// </exception>
    public static IServiceCollection AddServiceTrainBus(
        this IServiceCollection serviceCollection,
        ServiceLifetime serviceTrainLifetime = ServiceLifetime.Transient,
        params Assembly[] assemblies
    ) =>
        AddServiceTrainBusCore(
            serviceCollection,
            serviceTrainLifetime,
            assemblies,
            withRunRecording: true
        );

    // withRunRecording: whether to register the services that read or write the run-record tables
    // (the execution service, the run starters, the local run executor, work-queue promotion and the
    // invoked-train launcher). Each needs an IDataContextProviderFactory, which only a data provider
    // registers, so AddMediator passes HasDataProvider (mediator/0006).
    private static IServiceCollection AddServiceTrainBusCore(
        IServiceCollection serviceCollection,
        ServiceLifetime serviceTrainLifetime,
        Assembly[] assemblies,
        bool withRunRecording
    )
    {
        RefuseSingletonTrainLifetime(
            serviceTrainLifetime,
            nameof(serviceTrainLifetime),
            nameof(AddServiceTrainBus)
        );

        // The library train that asks a lexicon's decisions is in the state machines' assembly, which the scan reads
        // for the generic mutations; it is registered only where a served machine makes a decision.
        var trainRegistry = new TrainRegistry(
            assemblies,
            type =>
                Trax.StateMachine.Persistence.Decisions.DecideTrainRegistration.Scanned(
                    type,
                    serviceCollection
                )
        );

        // The concurrency limiter, the execution service and both startup checks need one, so a
        // collection without it cannot start. AddMediator registers its own first, which wins.
        serviceCollection.TryAddSingleton(
            new MediatorConfiguration
            {
                TrainLifetime = serviceTrainLifetime,
                Assemblies = [.. assemblies],
            }
        );

        // Prepended, not appended, so they run before any hosted service the host registered before
        // it called into Trax. Reverse order, because each goes to the front: the chain check ends
        // up first.
        serviceCollection.PrependHostedService<AuthorizationRegistrationValidator>();
        serviceCollection.PrependHostedService<Services.ChainVerification.TrainChainStartupValidator>();

        AddBusAndDiscoveryServices(serviceCollection, trainRegistry)
            // A singleton, because a singleton the host registers may inject it and ValidateScopes
            // is on by default in Development. It holds no per-scope state: EnqueueContextAccessor
            // keeps its value in a static AsyncLocal, so a singleton's accessor reads the current
            // enqueue. It needs no data provider: with none, nothing ever sets it.
            .AddSingleton<IEnqueueContextAccessor, EnqueueContextAccessor>();

        // Without a data provider these could not be constructed, and a host that validates its
        // container (ValidateOnBuild, on by default in Development) would refuse to start even
        // though it never queues a train (mediator/0006).
        if (withRunRecording)
            AddRunRecordingServices(serviceCollection);

        return serviceCollection.RegisterServiceTrains(
            trainRegistry.DiscoveredTrains,
            serviceTrainLifetime
        );
    }

    /// <summary>
    /// The services that read or write the run-record tables, all of which need an
    /// <see cref="IDataContextProviderFactory"/>.
    /// </summary>
    private static IServiceCollection AddRunRecordingServices(
        IServiceCollection serviceCollection
    ) =>
        serviceCollection
            .AddSingleton<Services.RunStarters.IRunStarters, Services.RunStarters.RunStarters>()
            .AddScoped<IRunExecutor>(sp => new LocalRunExecutor(
                sp.GetRequiredService<ITrainBus>(),
                sp.GetRequiredService<IDataContextProviderFactory>(),
                sp
            ))
            // A singleton for the same reason as the enqueue context accessor: it creates a context
            // per call from a singleton factory, so it holds no per-scope state.
            .AddSingleton<IWorkQueuePromotion, WorkQueuePromotion>()
            .AddScoped<ITrainExecutionService, TrainExecutionService>()
            // Queues the train a state machine's invoking state runs, through the execution service
            // above and into the caller's transaction. Registered whether or not the host has
            // machines; AddStateMachines' startup check refuses a machine that invokes trains
            // without it.
            .AddScoped<
                Trax.StateMachine.Persistence.IInvokedTrainLauncher,
                Services.InvokedTrains.InvokedTrainLauncher
            >();

    private static IServiceCollection AddBusAndDiscoveryServices(
        IServiceCollection serviceCollection,
        TrainRegistry trainRegistry
    )
    {
        serviceCollection
            .AddSingleton<IServiceCollection>(serviceCollection)
            .AddSingleton<ITrainRegistry>(trainRegistry)
            .AddSingleton<ITrainDiscoveryService, TrainDiscoveryService>()
            .AddSingleton<
                Services.ChainVerification.ITrainChainGraphs,
                Services.ChainVerification.TrainChainGraphs
            >()
            .AddSingleton<IConcurrencyLimiter, ConcurrencyLimiter>()
            .AddSingleton<ITrustedExecutionScope, TrustedExecutionScope>()
            .AddScoped<ITrainBus, TrainBus>();
        // Default null-returning principal provider, unless the host registered its own first.
        // AddTraxApi replaces it with an HttpContext-backed one so per-principal concurrency caps
        // activate.
        serviceCollection.TryAddSingleton<ICurrentPrincipalProvider, NullPrincipalProvider>();
        return serviceCollection;
    }
}
