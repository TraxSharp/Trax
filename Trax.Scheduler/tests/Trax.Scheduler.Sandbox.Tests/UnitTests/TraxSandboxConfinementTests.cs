using Microsoft.Extensions.DependencyInjection;
using Trax.Core.Exceptions;
using Trax.Core.Functional;
using Trax.Effect.Data.InMemory.Extensions;
using Trax.Effect.Extensions;
using Trax.Mediator.Extensions;
using Trax.Mediator.Services.TrainBus;
using Trax.Mediator.Services.TrainExecution;
using Trax.Scheduler.Extensions;
using Trax.Scheduler.Sandbox.Image;
using Trax.Scheduler.Sandbox.Tests.Fakes;

namespace Trax.Scheduler.Sandbox.Tests.UnitTests;

/// <summary>
/// A [TraxSandbox] train runs only in a sandbox. A hub that registers the train library, as it
/// must for <c>ITraxSandbox</c> to read the declaration, still refuses to run it by any other
/// path, so hostile input never reaches the train in the hub's process.
///
/// <para>Enforces <c>docs/adr/0020-a-sandbox-is-started-only-by-the-launcher-from-a-fixed-request.md</c>.</para>
/// </summary>
[Property("adr", "docs/adr/0020-a-sandbox-is-started-only-by-the-launcher-from-a-fixed-request.md")]
[TestFixture]
public class TraxSandboxConfinementTests
{
    private const string Adr =
        "docs/adr/0020-a-sandbox-is-started-only-by-the-launcher-from-a-fixed-request.md";

    private const string Refusal = "*runs only inside a sandbox*";

    private static ServiceProvider Host(Action<IServiceCollection>? more = null)
    {
        var services = new ServiceCollection()
            .AddLogging()
            .AddTrax(trax =>
                trax.AddEffects(effects => effects.UseInMemory())
                    .AddMediator(typeof(HostileTrain).Assembly, typeof(EchoInSandboxTrain).Assembly)
            );
        more?.Invoke(services);
        return services.BuildServiceProvider();
    }

    private static async Task RefusedOnTheHubAsync(Func<IServiceProvider, Task> run)
    {
        var before = EchoInSandboxTrain.Ran;
        var hub = Host();
        await using (hub.ConfigureAwait(false))
        {
            var scope = hub.CreateAsyncScope();
            await using (scope.ConfigureAwait(false))
                await FluentActions
                    .Awaiting(() => run(scope.ServiceProvider))
                    .Should()
                    .ThrowAsync<TrainException>()
                    .WithMessage(Refusal, Adr)
                    .ConfigureAwait(false);
        }

        EchoInSandboxTrain
            .Ran.Should()
            .Be(before, "the train's junction must not run on a hub (" + Adr + ")");
    }

    [Test]
    public Task TrainBus_OnAHub_IsRefused() =>
        RefusedOnTheHubAsync(sp =>
            sp.GetRequiredService<ITrainBus>().RunAsync<string>(new EchoRequest("hi"))
        );

    [Test]
    public Task TrainBusByName_OnAHub_IsRefused() =>
        RefusedOnTheHubAsync(sp =>
            sp.GetRequiredService<ITrainBus>()
                .RunByNameAsync<string>(
                    typeof(IEchoInSandboxTrain).FullName ?? "",
                    new EchoRequest("hi"),
                    CancellationToken.None
                )
        );

    [Test]
    public Task ExecutionService_OnAHub_IsRefused() =>
        RefusedOnTheHubAsync(sp =>
            sp.GetRequiredService<ITrainExecutionService>()
                .RunAsync(typeof(IEchoInSandboxTrain).FullName ?? "", """{"text":"hi"}""")
        );

    [Test]
    public Task InjectedAndRun_OnAHub_IsRefused() =>
        RefusedOnTheHubAsync(sp =>
            sp.GetRequiredService<IEchoInSandboxTrain>().Run(new EchoRequest("hi"))
        );

    [Test]
    public Task InjectedAndRunEither_OnAHub_IsRefused() =>
        RefusedOnTheHubAsync(async sp =>
        {
            var train = (EchoInSandboxTrain)sp.GetRequiredService<IEchoInSandboxTrain>();
            _ = await train.RunEither(new EchoRequest("hi")).ConfigureAwait(false);
        });

    [Test]
    public async Task TrainBus_InTheSandboxImage_Runs()
    {
        var root = Path.Combine(Path.GetTempPath(), "trax-sbx-" + Guid.NewGuid().ToString("N"));
        var image = Host(services =>
            services.AddTraxSandboxRunner(root, Path.Combine(root, "scratch"))
        );
        await using (image.ConfigureAwait(false))
        {
            var scope = image.CreateAsyncScope();
            await using (scope.ConfigureAwait(false))
            {
                var output = await scope
                    .ServiceProvider.GetRequiredService<ITrainBus>()
                    .RunAsync<string>(new EchoRequest("hi"));

                output.Should().Be("hi", Adr);
            }
        }
    }
}
