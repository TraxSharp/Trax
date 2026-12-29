using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Trax.Effect.Configuration.ClientExport;
using Trax.Effect.Configuration.Deploy;
using Trax.Effect.Data.Extensions;
using Trax.Effect.Data.InMemory.Extensions;
using Trax.Effect.Extensions;

namespace Trax.Effect.Tests.Integration.UnitTests.Configuration;

/// <summary>
/// <c>--trax-check</c>: the host runs its startup checks and exits without serving, a refusal escapes with its
/// message, and a host that serves anyway is refused.
/// </summary>
[TestFixture]
public class TraxCheckTests
{
    [TestCase(new[] { "--trax-check" }, true)]
    [TestCase(new[] { "--environment", "Production", "--trax-check" }, true)]
    [TestCase(new[] { "--trax-checks" }, false)]
    [TestCase(new string[0], false)]
    public void The_argument_is_read_from_the_command_line(string[] args, bool expected) =>
        TraxCheck.RequestedIn(args).Should().Be(expected);

    [Test]
    public async Task A_checking_host_runs_its_checks_and_does_not_serve()
    {
        var check = new RecordingCheck(refuses: false);
        var host = Host(check);
        // Bounded, so a host that serves instead of checking returns rather than waiting for a shutdown.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        await host
            .Host.RunTraxAsync(
                ["--trax-check"],
                processExportPath: null,
                processMigrates: false,
                timeout.Token
            )
            .ConfigureAwait(false);

        check.Runs.Should().Be(1);
        host.Host.Started.Should().BeFalse("a check starts no hosted service and serves nothing");
        await host.Provider.DisposeAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task A_check_that_refuses_ends_the_run_with_its_message()
    {
        var host = Host(new RecordingCheck(refuses: true));

        var run = async () =>
            await host
                .Host.RunTraxAsync(
                    [],
                    processExportPath: null,
                    processMigrates: false,
                    CancellationToken.None,
                    processChecks: true
                )
                .ConfigureAwait(false);

        await run.Should()
            .ThrowAsync<InvalidOperationException>()
            .WithMessage("refused by the check");
        host.Host.Started.Should().BeFalse();
        await host.Provider.DisposeAsync().ConfigureAwait(false);
    }

    [Test]
    public void A_checking_process_skips_the_database_and_refuses_to_serve()
    {
        var services = new ServiceCollection();

        TraxCheck.SkipsDatabase(services, requested: true).Should().BeTrue();

        services
            .Should()
            .Contain(sd =>
                sd.ServiceType == typeof(IHostedService)
                && sd.ImplementationType == typeof(CheckServeGate)
            );
    }

    [Test]
    public void A_checking_host_with_no_data_provider_refuses_to_serve()
    {
        var services = new ServiceCollection();
        services.AddTrax(
            trax => trax.AddEffects(),
            exportsDeploy: false,
            migrates: false,
            exportsClient: false,
            checks: true
        );

        services
            .Should()
            .ContainSingle(sd =>
                sd.ServiceType == typeof(IHostedService)
                && sd.ImplementationType == typeof(CheckServeGate)
            );
    }

    [Test]
    public async Task The_gate_refuses_a_checking_process_that_starts_to_serve()
    {
        var act = async () =>
            await new CheckServeGate().StartAsync(CancellationToken.None).ConfigureAwait(false);

        await act.Should()
            .ThrowAsync<InvalidOperationException>()
            .WithMessage("*--trax-check*RunTraxAsync*");
    }

    private static (ServiceProvider Provider, StartingHost Host) Host(RecordingCheck check)
    {
        var services = new ServiceCollection();
        services.AddTrax(trax => trax.AddEffects(effects => effects.UseInMemory()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService>(check));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, NotACheck>());
        var provider = services.BuildServiceProvider();
        return (provider, new StartingHost(provider));
    }

    private sealed class RecordingCheck(bool refuses) : IHostedService, ITraxStartupCheck
    {
        public int Runs { get; private set; }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            Runs++;
            return refuses
                ? throw new InvalidOperationException("refused by the check")
                : Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    /// <summary>A hosted service that is not a check: a check never starts it.</summary>
    private sealed class NotACheck : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("a check started a hosted service that is not one");

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    /// <summary>A host that records whether anything started it.</summary>
    private sealed class StartingHost(IServiceProvider services) : IHost
    {
        public bool Started { get; private set; }

        public IServiceProvider Services { get; } = services;

        public Task StartAsync(CancellationToken cancellationToken = default)
        {
            Started = true;
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public void Dispose() { }
    }
}
