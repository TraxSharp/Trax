using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Trax.Core.Exceptions;
using Trax.Core.Extensions;
using Trax.Effect.Configuration.Deploy;
using Trax.Effect.Data.Services.IDataContextFactory;
using Trax.Effect.Data.Services.SqlDialect;
using Trax.Effect.Extensions;
using Trax.Scheduler.Configuration;
using Trax.Scheduler.Services.CancellationRegistry;
using Trax.Scheduler.Services.DecisionRecording;
using Trax.Scheduler.Services.Deploy;
using Trax.Scheduler.Services.DormantDependentContext;
using Trax.Scheduler.Services.JobSubmitter;
using Trax.Scheduler.Services.RequestHandler;
using Trax.Scheduler.Services.RequestSigning;
using Trax.Scheduler.Services.RunExecutor;
using Trax.Scheduler.Services.TraxScheduler;
using Trax.Scheduler.Trains.JobRunner;
using Trax.StateMachine.Persistence;

namespace Trax.Scheduler.Extensions;

/// <summary>
/// Extension methods for setting up a remote job runner endpoint.
/// </summary>
/// <remarks>
/// These methods register the minimal services needed to run <see cref="JobRunnerTrain"/>
/// without the full scheduler (no ManifestManager, no JobDispatcher, no polling services).
/// Use this on the remote side — the process that receives and executes jobs dispatched
/// by a scheduler configured with <c>UseRemoteWorkers()</c>.
/// </remarks>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/scheduler-api/add-trax-job-runner">SDK reference</seealso>
public static class JobRunnerExtensions
{
    /// <summary>
    /// Registers the minimal DI services needed to run <see cref="JobRunnerTrain"/>,
    /// including the <see cref="ITraxRequestHandler"/> the runner entry points call,
    /// with no runner posture configured.
    /// </summary>
    /// <remarks>
    /// Enough for a host that needs <see cref="ITraxScheduler"/> without mapping a runner endpoint.
    /// A host that maps <see cref="UseTraxJobRunner"/> or <see cref="UseTraxRunEndpoint"/>, or runs
    /// an SQS or Lambda runner, calls the overload that configures <see cref="TraxJobRunnerOptions"/>;
    /// without a posture those entry points refuse to start. The registered
    /// <see cref="ITraxRequestHandler"/> verifies nothing itself, so a host does not call it from
    /// an entry point of its own.
    /// </remarks>
    public static IServiceCollection AddTraxJobRunner(this IServiceCollection services) =>
        services.AddTraxJobRunner(_ => { });

    /// <summary>
    /// Registers the minimal DI services needed to run <see cref="JobRunnerTrain"/>,
    /// including the <see cref="ITraxRequestHandler"/> the runner entry points call,
    /// and the posture every runner entry point enforces.
    /// </summary>
    /// <remarks>
    /// This registers only the execution pipeline — no scheduling, no dispatching, no polling.
    /// The remote process must also call <c>AddTrax()</c> with <c>AddEffects()</c>,
    /// <c>UsePostgres()</c>, and <c>AddMediator()</c> to register the effect system and train assemblies.
    /// </remarks>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">
    /// Sets the posture: a <see cref="TraxJobRunnerOptions.SigningKey"/> shared with the scheduler,
    /// an <see cref="TraxJobRunnerOptions.AuthorizationPolicy"/>, or
    /// <see cref="TraxJobRunnerOptions.AllowUnsignedRequests"/>.
    /// </param>
    public static IServiceCollection AddTraxJobRunner(
        this IServiceCollection services,
        Action<TraxJobRunnerOptions> configure
    )
    {
        ArgumentNullException.ThrowIfNull(configure);

        var runnerOptions = new TraxJobRunnerOptions();
        configure(runnerOptions);
        runnerOptions.Validate();

        services.AddSingleton(runnerOptions);
        services.TryAddSingleton<INonceStore>(sp => CreateNonceStore(sp, runnerOptions));
        services.AddSingleton(sp => new RunnerRequestVerifier(
            runnerOptions,
            sp.GetRequiredService<ILogger<RunnerRequestVerifier>>(),
            // Only a signing key has nonces to keep, so a runner without one needs no store.
            runnerOptions.SigningKey
                is null
                ? null
                : sp.GetRequiredService<INonceStore>(),
            sp.GetService<TimeProvider>()
        ));

        // A runner-only host gets an empty scheduler configuration (no manifests, no polling).
        // Everything below that AddScheduler also registers is TryAdd: a scheduler host that also
        // maps a runner endpoint keeps the configuration, registry and services it configured,
        // whichever of the two calls came first.
        services.TryAddSingleton(new SchedulerConfiguration());

        // Cancellation registry (singleton — shared across all requests)
        services.TryAddSingleton<ICancellationRegistry, CancellationRegistry>();

        // The clock the runner stamps its rows from, unless the host registered its own.
        services.TryAddSingleton(TimeProvider.System);

        // Runtime scheduler interface, built as AddScheduler builds it so its callers are authorized.
        TraxSchedulerRegistration.TryAdd(services);

        // Dependent train context
        services.TryAddScoped<DormantDependentContext>();
        services.TryAddScoped<IDormantDependentContext>(sp =>
            sp.GetRequiredService<DormantDependentContext>()
        );

        // JobRunnerTrain (uses AddScopedTraxRoute for property injection)
        services.AddScopedTraxRoute<IJobRunnerTrain, JobRunnerTrain>();

        // What a junction of an invoked train injects to learn its instance and owner.
        InvokedRunScope.Register(services);

        // A runner runs trains, so it refuses to start when the ones that ask a decider cannot
        // replay a requeue's recorded decisions. Added once, whether AddScheduler added it too or not.
        DecisionRecordingStartupCheck.Register(services);

        // Hosting-agnostic request handler
        services.AddScoped<ITraxRequestHandler, TraxRequestHandler>();

        // A host that maps a runner endpoint reports the job-runner role to a deploy export.
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IDeployManifestSource, JobRunnerDeployManifestSource>()
        );

        return services;
    }

    /// <summary>
    /// The store a signing runner keeps accepted nonces in: the database, which every instance of
    /// the runner shares, unless the host chose memory (see scheduler/0009).
    /// </summary>
    private static INonceStore CreateNonceStore(
        IServiceProvider services,
        TraxJobRunnerOptions runnerOptions
    )
    {
        if (runnerOptions.InMemoryNonceStore)
            return new InMemoryNonceStore();

        if (
            services.GetService<ISqlDialect>() is not { } dialect
            || services.GetService<IDataContextProviderFactory>() is not { } contexts
        )
            throw new InvalidOperationException(
                "A Trax runner with a SigningKey keeps the nonces it accepts in the database, so that "
                    + "every instance of the runner refuses a repeated request, and this host has no "
                    + "relational data provider (UsePostgres or UseSqlite). Add one, register an "
                    + "INonceStore, or call UseInMemoryNonceStore() if the runner runs as one instance."
            );

        return new DatabaseNonceStore(contexts, dialect);
    }

    /// <summary>
    /// Maps a POST endpoint that receives and executes job requests from a remote scheduler.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder</param>
    /// <param name="route">The route to map (default: "/trax/execute")</param>
    /// <returns>The route handler builder for further configuration</returns>
    /// <remarks>
    /// Delegates to <see cref="ITraxRequestHandler.ExecuteJobAsync"/> for the actual execution.
    /// Enforces the posture configured by <c>AddTraxJobRunner(runner => ...)</c>, and throws
    /// while mapping when there is none. With a signing key, a request whose
    /// <c>Trax-Signature</c> header is missing, malformed or stale is refused with 401 before its
    /// body is read, and the body is verified before it is parsed as an envelope. A body over
    /// <see cref="TraxJobRunnerOptions.MaxRequestBodyBytes"/> is refused with 413. An
    /// <see cref="TraxJobRunnerOptions.AuthorizationPolicy"/> is applied to the endpoint. Refusals
    /// are logged as a warning at most once a minute. Returns a <see cref="RemoteJobResponse"/>
    /// with structured error fields on failure; the detail stays in this process's log.
    /// </remarks>
    public static RouteHandlerBuilder UseTraxJobRunner(
        this IEndpointRouteBuilder endpoints,
        string route = "/trax/execute"
    )
    {
        var runnerOptions = RequirePosture(endpoints, route);

        var builder = endpoints
            .MapPost(
                route,
                async (
                    HttpRequest httpRequest,
                    ITraxRequestHandler handler,
                    RunnerRequestVerifier verifier,
                    ILogger<JobRunnerTrain> logger
                ) =>
                {
                    var (request, refused) = await ReadEnvelopeAsync<RemoteJobRequest>(
                            httpRequest,
                            verifier,
                            RunnerRequestPurpose.Execute
                        )
                        .ConfigureAwait(false);
                    if (request is null)
                        return refused.NotNull();

                    try
                    {
                        var result = await handler
                            .ExecuteJobAsync(request, CancellationToken.None)
                            .ConfigureAwait(false);
                        return Results.Ok(new RemoteJobResponse(result.MetadataId));
                    }
                    catch (Exception ex)
                    {
                        logger.LogError(
                            ex,
                            "Remote job execution failed for Metadata {MetadataId}",
                            request.MetadataId
                        );
                        return Results.Ok(BuildJobErrorResponse(request.MetadataId, ex));
                    }
                }
            )
            .Accepts<RemoteJobRequest>("application/json")
            .WithMetadata(JobRunnerEndpointMetadata.Instance);

        return ApplyPolicy(builder, runnerOptions);
    }

    /// <summary>
    /// Maps a POST endpoint that receives synchronous run requests and returns the train output.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder</param>
    /// <param name="route">The route to map (default: "/trax/run")</param>
    /// <returns>The route handler builder for further configuration</returns>
    /// <remarks>
    /// Delegates to <see cref="ITraxRequestHandler.RunTrainAsync"/> for the actual execution.
    /// Unlike <see cref="UseTraxJobRunner"/> which is fire-and-forget (queue path), this endpoint
    /// blocks until the train completes and returns the serialized output in the response body.
    /// Enforces the same posture as <see cref="UseTraxJobRunner"/>, and throws while mapping when
    /// there is none. Returns a <see cref="RemoteRunResponse"/> with structured error fields on failure.
    /// </remarks>
    public static RouteHandlerBuilder UseTraxRunEndpoint(
        this IEndpointRouteBuilder endpoints,
        string route = "/trax/run"
    )
    {
        var runnerOptions = RequirePosture(endpoints, route);
        // Mapping is synchronous and happens once, at startup, so the check is waited on here;
        // it logs before the endpoint can serve a run.
        TraxRequestHandler
            .WarnIfExecutionServiceReplacedAsync(
                endpoints.ServiceProvider,
                endpoints.ServiceProvider.GetRequiredService<ILogger<TraxRequestHandler>>(),
                route
            )
            .GetAwaiter()
            .GetResult();

        var builder = endpoints
            .MapPost(
                route,
                async (
                    HttpRequest httpRequest,
                    ITraxRequestHandler handler,
                    RunnerRequestVerifier verifier,
                    ILogger<TraxRequestHandler> logger
                ) =>
                {
                    var (request, refused) = await ReadEnvelopeAsync<RemoteRunRequest>(
                            httpRequest,
                            verifier,
                            RunnerRequestPurpose.Run
                        )
                        .ConfigureAwait(false);
                    if (request is null)
                        return refused.NotNull();

                    RemoteRunResponse response;
                    try
                    {
                        response = await handler
                            .RunTrainAsync(request, CancellationToken.None)
                            .ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        logger.LogError(
                            ex,
                            "Remote run execution failed for train {TrainName}",
                            request.TrainName
                        );
                        response = TraxRequestHandler.BuildErrorResponse(ex);
                    }

                    return SignedRunResponse(httpRequest, verifier, response);
                }
            )
            .Accepts<RemoteRunRequest>("application/json")
            .WithMetadata(JobRunnerEndpointMetadata.Instance);

        return ApplyPolicy(builder, runnerOptions);
    }

    /// <summary>
    /// A run's answer, written as the exact bytes it is signed over. With a signing key it carries
    /// <see cref="RunnerRequestSignature.ResponseHeaderName"/>, bound to the request it answers, so
    /// the scheduler accepts it only as the answer to that request; without one it goes unsigned.
    /// </summary>
    internal static IResult SignedRunResponse(
        HttpRequest httpRequest,
        RunnerRequestVerifier verifier,
        RemoteRunResponse response
    )
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(response, RemoteRunJson.Write);
        var signature = verifier.SignResponse(
            RunnerRequestPurpose.Run,
            httpRequest.Headers[RunnerRequestSignature.HeaderName].ToString(),
            body
        );
        if (signature is not null)
            httpRequest.HttpContext.Response.Headers[RunnerRequestSignature.ResponseHeaderName] =
                signature;

        return Results.Bytes(body, "application/json; charset=utf-8");
    }

    /// <summary>
    /// The error a queued-job entry point reports back. A <see cref="TrainException"/>'s message is
    /// Trax's own account of the failure and travels; anything else stays in this process's log.
    /// </summary>
    internal static RemoteJobResponse BuildJobErrorResponse(long metadataId, Exception ex) =>
        new(
            metadataId,
            IsError: true,
            ErrorMessage: ex is TrainException
                ? ex.Message
                : TraxRequestHandler.UnreportedFailureMessage,
            ExceptionType: ex.GetType().Name
        );

    private static TraxJobRunnerOptions RequirePosture(
        IEndpointRouteBuilder endpoints,
        string route
    )
    {
        var verifier =
            endpoints.ServiceProvider.GetService<RunnerRequestVerifier>()
            ?? throw new InvalidOperationException(
                $"Mapping the Trax runner endpoint '{route}' requires AddTraxJobRunner(runner => ...) "
                    + "with a SigningKey, an AuthorizationPolicy, or AllowUnsignedRequests()."
            );

        verifier.EnsurePosture(route, policyApplies: true);
        return endpoints.ServiceProvider.GetRequiredService<TraxJobRunnerOptions>();
    }

    private static RouteHandlerBuilder ApplyPolicy(
        RouteHandlerBuilder builder,
        TraxJobRunnerOptions runnerOptions
    ) =>
        runnerOptions.AuthorizationPolicy is { } policy
            ? builder.RequireAuthorization(policy)
            : builder;

    /// <summary>
    /// How the two endpoints read their envelope: the web defaults ASP.NET binds with, plus a
    /// refusal of repeated properties. Scoped to these endpoints rather than set on the host's
    /// JSON options, which govern every other endpoint the host maps.
    /// </summary>
    private static readonly JsonSerializerOptions EnvelopeOptions = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = false,
        RespectRequiredConstructorParameters = false,
        AllowDuplicateProperties = false,
    };

    /// <summary>
    /// Reads the request body as <typeparamref name="T"/>, or returns the response that refuses
    /// it: 415 for a body that is not JSON, 401 for a missing, malformed or stale signature
    /// header before the body is read, 413 for a body over
    /// <see cref="TraxJobRunnerOptions.MaxRequestBodyBytes"/>, 401 for a signature the body does
    /// not match, 400 for one that does not parse, repeats a property (in any case), or is
    /// <see langword="null"/>.
    /// </summary>
    private static async Task<(T? Envelope, IResult? Refused)> ReadEnvelopeAsync<T>(
        HttpRequest request,
        RunnerRequestVerifier verifier,
        RunnerRequestPurpose purpose
    )
        where T : class
    {
        if (!request.HasJsonContentType())
            return (null, Results.StatusCode(StatusCodes.Status415UnsupportedMediaType));

        // The signature covers the exact bytes, so they are read once and both checked and parsed.
        var (body, refusedStatus) = await verifier
            .ReadVerifiedBodyAsync(request, purpose)
            .ConfigureAwait(false);
        if (refusedStatus is { } status)
            return (null, Results.StatusCode(status));

        try
        {
            var envelope = JsonSerializer.Deserialize<T>(body.Span, EnvelopeOptions);

            return envelope is null ? (null, Results.BadRequest()) : (envelope, null);
        }
        catch (JsonException)
        {
            return (null, Results.BadRequest());
        }
    }
}
