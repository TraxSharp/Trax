using Amazon.Lambda;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Trax.Effect.Configuration.Deploy;
using Trax.Mediator.Services.RunExecutor;
using Trax.Scheduler.Configuration;
using Trax.Scheduler.Lambda.Configuration;
using Trax.Scheduler.Lambda.Services;
using Trax.Scheduler.Services.JobSubmitter;

namespace Trax.Scheduler.Lambda.Extensions;

/// <summary>
/// Extension methods for configuring AWS Lambda-based job dispatch on the scheduler.
/// </summary>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/scheduler-api/use-lambda-workers">SDK reference</seealso>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/scheduler-api/use-lambda-run">SDK reference</seealso>
public static class LambdaSchedulerExtensions
{
    /// <summary>
    /// Routes specific trains to an AWS Lambda function for execution via direct SDK invocation.
    /// </summary>
    /// <remarks>
    /// Trains not included in the <paramref name="routing"/> configuration continue to execute
    /// locally via <c>PostgresJobSubmitter</c> and <c>LocalWorkerService</c>.
    /// Only the trains specified via <c>ForTrain&lt;T&gt;()</c> are dispatched to Lambda.
    ///
    /// Trains can also be marked with <c>[TraxRemote]</c> to opt into remote execution without
    /// explicit <c>ForTrain&lt;T&gt;()</c> routing. Builder routing takes precedence over the attribute.
    /// A scheduler with a <c>[TraxRemote]</c> train and no remote submitter at all (this,
    /// <c>UseRemoteWorkers</c>, <c>UseSqsWorkers</c> or <c>UseLambdaWorkers</c>) refuses to build,
    /// rather than run the train locally.
    ///
    /// Jobs are sent as <see cref="Trax.Scheduler.Services.Lambda.LambdaEnvelope"/> payloads using
    /// <c>InvocationType.Event</c> (fire-and-forget). The Lambda function receives the payload
    /// via <c>TraxLambdaFunction</c> and executes the train.
    ///
    /// No public endpoint is created — access is governed by IAM policies. The calling service
    /// needs <c>lambda:InvokeFunction</c> permission on the target function.
    ///
    /// Set up the Lambda side with <c>TraxLambdaFunction</c> from <c>Trax.Runner.Lambda</c>.
    /// </remarks>
    /// <param name="builder">The scheduler configuration builder</param>
    /// <param name="configure">Action to configure the Lambda function name and client options</param>
    /// <param name="routing">Action to specify which trains should be dispatched to Lambda</param>
    /// <returns>The builder for method chaining</returns>
    public static SchedulerConfigurationBuilder UseLambdaWorkers(
        this SchedulerConfigurationBuilder builder,
        Action<LambdaWorkerOptions> configure,
        Action<SubmitterRouting>? routing = null
    )
    {
        var options = new LambdaWorkerOptions();
        configure(options);
        if (options.SigningKey is not null)
            Trax.Scheduler.Services.RequestSigning.RunnerRequestSignature.EnsureKey(
                options.SigningKey,
                nameof(LambdaWorkerOptions.SigningKey)
            );

        var submitterRouting = new SubmitterRouting();
        routing?.Invoke(submitterRouting);

        // Each call keeps its own options and its own client, so a second call for another
        // function neither takes over the first one's trains nor shares its settings.
        var clientKey = $"Trax.LambdaWorkers.{Guid.NewGuid():N}";

        builder.AddRoutedSubmitter(
            new RoutedSubmitterRegistration(
                submitterRouting,
                typeof(LambdaJobSubmitter),
                services =>
                {
                    // The deploy export names the transport, so a deploy knows the host invokes Lambda.
                    DeployFact.Add(services, DeployFact.Transport, "lambda");
                    services.AddKeyedSingleton<IAmazonLambda>(
                        clientKey,
                        (_, _) =>
                        {
                            var config = new AmazonLambdaConfig();
                            options.ConfigureLambdaClient?.Invoke(config);
                            return new AmazonLambdaClient(config);
                        }
                    );

                    // The first call's options and submitter stay resolvable by type, as they
                    // were before routing was per registration.
                    services.TryAddSingleton(options);
                    services.TryAddSingleton<IAmazonLambda>(sp =>
                        sp.GetRequiredKeyedService<IAmazonLambda>(clientKey)
                    );
                    services.TryAddScoped<LambdaJobSubmitter>();
                }
            )
            {
                CreateSubmitter = services => new LambdaJobSubmitter(
                    services.GetRequiredKeyedService<IAmazonLambda>(clientKey),
                    options,
                    services.GetRequiredService<ILogger<LambdaJobSubmitter>>(),
                    services.GetRequiredService<TimeProvider>()
                ),
                Description = $"UseLambdaWorkers({options.FunctionName})",
            }
        );

        return builder;
    }

    /// <summary>
    /// Offloads synchronous run execution to an AWS Lambda function via direct SDK invocation.
    /// </summary>
    /// <remarks>
    /// Overrides the default <c>LocalRunExecutor</c> with <see cref="LambdaRunExecutor"/>.
    /// When a GraphQL <c>run*</c> mutation is called, the request is sent to the configured
    /// Lambda function using <c>InvocationType.RequestResponse</c> and blocks until the train
    /// completes. The Lambda function returns the serialized train output in the response payload.
    ///
    /// Without this, runs execute in-process via <c>LocalRunExecutor</c> (the default).
    ///
    /// No public endpoint is created — access is governed by IAM policies.
    ///
    /// Set up the Lambda side with <c>TraxLambdaFunction</c> from <c>Trax.Runner.Lambda</c>.
    /// </remarks>
    /// <param name="builder">The scheduler configuration builder</param>
    /// <param name="configure">Action to configure the Lambda function name and client options</param>
    /// <returns>The builder for method chaining</returns>
    public static SchedulerConfigurationBuilder UseLambdaRun(
        this SchedulerConfigurationBuilder builder,
        Action<LambdaRunOptions> configure
    )
    {
        builder.SetRemoteRunRegistration(services =>
        {
            var options = new LambdaRunOptions();
            configure(options);
            if (options.SigningKey is not null)
                Trax.Scheduler.Services.RequestSigning.RunnerRequestSignature.EnsureKey(
                    options.SigningKey,
                    nameof(LambdaRunOptions.SigningKey)
                );
            services.AddSingleton(options);
            DeployFact.Add(services, DeployFact.Transport, "lambda");

            services.AddSingleton<IAmazonLambda>(_ =>
            {
                var config = new AmazonLambdaConfig();
                options.ConfigureLambdaClient?.Invoke(config);
                return new AmazonLambdaClient(config);
            });

            services.AddScoped<IRunExecutor, LambdaRunExecutor>();
        });

        return builder;
    }
}
