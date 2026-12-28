namespace Trax.Mediator.Testing.Tests.Hosted;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Trax.Effect.Data.Services.DataContext;
using Trax.Effect.Enums;

/// <summary>
/// A train's container built in one statement: the test's registrations reach the train, a configuration after Trax
/// replaces what came before it, each run is recorded with its input, and a builder builds once.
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
}
