namespace Trax.Mediator.Testing.Tests.Hosted;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Trax.Effect.Data.Services.DataContext;
using Trax.Effect.Enums;

/// <summary>
/// A train's container built in one statement: the test's registrations reach the train, a configuration after Trax
/// replaces what came before it, each run is recorded with its input, a builder builds once, and what the host refuses
/// at startup the builder refuses too.
/// </summary>
[TestFixture]
public class TrainTestHostTests
{
    [Test]
    public async Task One_statement_builds_a_host_that_runs_the_train_with_the_tests_services()
    {
        await using var host = TrainTestHost
            .For<IGreetTrain>(s => s.AddSingleton(new Greeter("Hello")))
            .Build();

        var output = await host.Bus.RunAsync<GreetOutput>(new GreetInput("Ada"));

        output.Greeting.Should().Be("Hello, Ada");
    }

    [Test]
    public async Task A_configuration_after_trax_wins_over_the_tests_registrations()
    {
        await using var host = TrainTestHost
            .For<IGreetTrain>(s => s.AddSingleton(new Greeter("Hello")))
            .Configure(s => s.AddSingleton(new Greeter("Goodbye")))
            .Build();

        var output = await host.Bus.RunAsync<GreetOutput>(new GreetInput("Ada"));

        output.Greeting.Should().Be("Goodbye, Ada");
    }

    [Test]
    public async Task Each_run_is_recorded_in_memory_with_its_input()
    {
        await using var host = TrainTestHost
            .For<IGreetTrain>(s => s.AddSingleton(new Greeter("Hello")))
            .Build();

        await host.Bus.RunAsync<GreetOutput>(new GreetInput("Grace"));

        await using var scope = host.Services.CreateAsyncScope();
        var data = scope.ServiceProvider.GetRequiredService<IDataContext>();
        var run = await data.Metadatas.SingleAsync();
        run.TrainState.Should().Be(TrainState.Completed);
        run.Input.Should().Contain("Grace");
    }

    [Test]
    public async Task A_builder_builds_once()
    {
        var builder = TrainTestHost.For<IGreetTrain>(s => s.AddSingleton(new Greeter("Hi")));
        await using var host = builder.Build();

        FluentActions.Invoking(builder.Build).Should().Throw<InvalidOperationException>();
    }

    [Test]
    public void A_train_the_host_refuses_at_startup_is_refused_when_built()
    {
        // GreetJunction needs a Greeter, and nothing registers one: the host's chain check refuses this at startup.
        var build = () => TrainTestHost.For<IGreetTrain>().Build();

        build
            .Should()
            .Throw<Trax.Core.Exceptions.TrainException>()
            .WithMessage("*registered trains cannot run*GreetJunction*Greeter*");
    }

    [Test]
    public async Task Another_train_of_the_assembly_that_the_test_does_not_wire_is_not_checked()
    {
        // FarewellTrain needs a Farewell, which this test does not register: the host's start checks it, not this test.
        var build = () =>
            TrainTestHost.For<IGreetTrain>(s => s.AddSingleton(new Greeter("Hello"))).Build();

        await using var host = build.Should().NotThrow().Subject;
        FluentActions
            .Invoking(() => TrainTestHost.For<IFarewellTrain>().Build())
            .Should()
            .Throw<Trax.Core.Exceptions.TrainException>()
            .WithMessage("*FarewellJunction*Farewell*");
    }

    [Test]
    public void A_singleton_that_captures_a_scoped_service_is_refused_when_built()
    {
        var build = () =>
            TrainTestHost
                .For<IGreetTrain>(s =>
                {
                    s.AddSingleton(new Greeter("Hello"));
                    s.AddScoped<ScopedClock>();
                    s.AddSingleton<CapturesTheClock>();
                })
                .Build();

        build.Should().Throw<AggregateException>().WithMessage("*Cannot consume scoped service*");
    }

    [Test]
    public async Task An_authorized_train_runs_through_the_bus_without_an_authorization_service()
    {
        // The bus authorizes nothing; the API host that does registers its own service. The test host has no API.
        await using var host = TrainTestHost
            .For<IGreetTrain>(s => s.AddSingleton(new Greeter("Hello")))
            .Build();

        var output = await host.Bus.RunAsync<GreetOutput>(new GreetInput("Ada"));

        output.Greeting.Should().Be("Hello, Ada");
    }

    private sealed class ScopedClock;

    private sealed class CapturesTheClock(ScopedClock clock)
    {
        public ScopedClock Clock { get; } = clock;
    }
}
