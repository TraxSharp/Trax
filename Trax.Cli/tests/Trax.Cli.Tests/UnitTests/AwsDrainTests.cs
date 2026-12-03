using System.Text.Json.Nodes;
using AwesomeAssertions;
using Trax.Cli.Deploy.Aws;
using Trax.Core.Extensions;
using Trax.Effect.Configuration.Deploy;

namespace Trax.Cli.Tests.UnitTests;

/// <summary>
/// An ECS deploy over a running stack drains the hosts after the migration and before the services roll (a task on
/// the migrate task definition with the drain's command), and ends the drain after the roll. ECS stops a container
/// within 120 seconds at most, so the drain finishes before the roll rather than in the stop
/// (<c>Trax.Cli/docs/adr/0007</c>).
/// </summary>
[Property("adr", "docs/adr/0007-hubs-roll-with-overlap-after-a-drain.md")]
public class AwsDrainTests
{
    private const string Adr =
        "see cli/0007 (docs/adr/0007-hubs-roll-with-overlap-after-a-drain.md)";
    private const string Tag = "20261124-120000-abc";

    private static (AwsDeployer, AwsDeployerTests.FakeAws, List<string>) Deployer(bool running)
    {
        var aws = new AwsDeployerTests.FakeAws();
        aws.Secrets.Add("orders-production/app/Stripe__ApiKey");
        if (running)
            aws.Existing = AwsDeployerTests.FakeAws.Running();
        var said = new List<string>();
        return (new AwsDeployer(aws, new AwsDeployerTests.FakeImages(), said.Add), aws, said);
    }

    private static Task<string?> Deploy(AwsDeployer deployer, bool force = false) =>
        deployer.DeployAsync(
            AwsStackTemplateTests.File_(),
            "/src/trax.deploy.json",
            "production",
            AwsStackTemplateTests.Exports(),
            Tag,
            CancellationToken.None,
            force
        );

    [Test]
    public async Task A_running_stack_is_drained_after_the_migration_and_resumed_after_the_roll()
    {
        var (deployer, aws, _) = Deployer(running: true);

        await Deploy(deployer);

        aws.Calls.Should()
            .Equal(
                [
                    "deploy-base",
                    "deploy",
                    "run-task",
                    "run-task drain",
                    "deploy",
                    "run-task resume",
                ],
                Adr
            );
        var drain = aws.Tasks[1];
        drain
            .TaskDefinition.Should()
            .Be("migrate-td", "the drain runs the new image, as the migration does");
        drain.Container.Should().Be(AwsStack.MigrateContainer);
        drain.Command.Should().Equal(TraxDrain.Argument, "00:10:00");
        drain.Environment.NotNull()[TraxMigrate.Variable].Should().Be(TraxMigrate.SkipValue);
        drain.Environment.Should().NotContainKey(TraxDrain.ForceVariable);
        drain
            .Environment.NotNull()[TraxDrain.HoldVariable]
            .Should()
            .Be(
                "01:00:00",
                "the roll and the circuit breaker's rollback run inside one stack update"
            );
        aws.Tasks[2].Command.Should().Equal(TraxDrain.ResumeArgument);
        aws.Tasks[0]
            .Command.Should()
            .BeNull("the migration runs the task definition's own command");
    }

    [Test]
    public async Task A_new_stack_has_nothing_to_drain()
    {
        var (deployer, aws, _) = Deployer(running: false);

        await Deploy(deployer);

        aws.Calls.Should().Equal("deploy-base", "deploy", "run-task", "deploy");
    }

    [Test]
    public async Task Force_reaches_the_drain_task()
    {
        var (deployer, aws, _) = Deployer(running: true);

        await Deploy(deployer, force: true);

        aws.Tasks[1].Environment.NotNull()[TraxDrain.ForceVariable].Should().Be("true");
    }

    [Test]
    public async Task A_drain_with_work_still_busy_refuses_with_its_log_and_rolls_nothing()
    {
        var (deployer, aws, _) = Deployer(running: true);
        aws.ExitCodes["drain"] = 134;
        aws.LogLines.Add(
            "Still busy after the drain's timeout of 00:10:00, so the drain was ended"
        );
        aws.LogLines.Add(
            "  run 42 Orders.IBillTrain (InProgress, since 2026-11-24 12:00:00Z, on task-1)"
        );

        var act = () => Deploy(deployer);

        (await act.Should().ThrowAsync<InvalidOperationException>()).WithMessage(
            "The drain ended with exit code 134, so no service was moved*run 42 Orders.IBillTrain*"
                + "*Work still busy at the timeout ends the drain*trax deploy --env production --force*"
        );
        aws.Calls.Should().Equal("deploy-base", "deploy", "run-task", "run-task drain");
    }

    [Test]
    public async Task A_drain_refused_by_an_operators_drain_says_to_resume_it_not_that_it_ended()
    {
        var (deployer, aws, _) = Deployer(running: true);
        aws.ExitCodes["drain"] = 1;
        aws.LogLines.Add(
            "A drain alice set is in force until 2026-12-02 18:00:00Z, so the deploy did not drain and nothing "
                + "should be replaced."
        );

        var act = () => Deploy(deployer);

        var thrown = (await act.Should().ThrowAsync<InvalidOperationException>()).Which.Message;
        thrown.Should().Contain("A drain alice set is in force");
        thrown
            .Should()
            .Contain("Resume")
            .And.Contain("trax deploy --env production --force")
            .And.NotContain("Work still busy at the timeout ends the drain");
        aws.Calls.Should().Equal("deploy-base", "deploy", "run-task", "run-task drain");
    }

    [Test]
    public async Task A_roll_that_fails_after_the_drain_still_ends_the_drain()
    {
        var (deployer, aws, _) = Deployer(running: true);
        aws.FailDeployNumber = 3;

        var act = () => Deploy(deployer);

        await act.Should().ThrowAsync<InvalidOperationException>();
        aws.Calls[^1].Should().Be("run-task resume");
    }

    [Test]
    public async Task An_AWS_error_during_the_roll_still_ends_the_drain()
    {
        var (deployer, aws, _) = Deployer(running: true);
        aws.FailDeployNumber = 3;
        aws.FailDeployWith = new HttpRequestException("the connection was reset");

        var act = () => Deploy(deployer);

        (await act.Should().ThrowAsync<InvalidOperationException>()).WithMessage(
            "the connection was reset*"
        );
        aws.Calls[^1].Should().Be("run-task resume");
    }

    [Test]
    public async Task An_AWS_error_while_the_drain_runs_ends_the_drain_and_rolls_nothing()
    {
        var (deployer, aws, _) = Deployer(running: true);
        aws.TaskFailures["drain"] = new HttpRequestException("the credentials expired");

        var act = () => Deploy(deployer);

        (await act.Should().ThrowAsync<InvalidOperationException>()).WithMessage(
            "Waiting for the drain failed*the credentials expired*"
        );
        aws.Calls.Should()
            .Equal(
                ["deploy-base", "deploy", "run-task", "run-task drain", "run-task resume"],
                "nothing rolls, and the hosts are not left drained"
            );
    }

    [Test]
    public async Task An_HTTP_timeout_during_the_roll_still_ends_the_drain()
    {
        var (deployer, aws, _) = Deployer(running: true);
        aws.FailDeployNumber = 3;
        aws.FailDeployWith = new TaskCanceledException("The request timed out");

        var act = () => Deploy(deployer);

        (await act.Should().ThrowAsync<InvalidOperationException>()).WithMessage(
            "The request timed out*"
        );
        aws.Calls[^1].Should().Be("run-task resume");
    }

    [Test]
    public async Task A_resume_task_the_API_refuses_leaves_the_deploy_done_and_says_the_drain_lapses()
    {
        var (deployer, aws, said) = Deployer(running: true);
        aws.TaskFailures["resume"] = new HttpRequestException("throttled");

        await Deploy(deployer);

        said.Should()
            .Contain(s =>
                s.Contains("Ending the drain failed (throttled)", StringComparison.Ordinal)
            );
    }

    [Test]
    public async Task A_resume_that_fails_leaves_the_deploy_done_and_says_the_drain_lapses()
    {
        var (deployer, aws, said) = Deployer(running: true);
        aws.ExitCodes["resume"] = 1;

        await Deploy(deployer);

        said.Should().Contain(s => s.Contains("lapses on its own", StringComparison.Ordinal));
    }

    [Test]
    public void Every_task_container_stops_within_fargates_most()
    {
        var runtime = AwsStackTemplateTests.Templates().Runtime;

        var definitions = ((JsonObject)runtime["Resources"].NotNull())
            .Where(r =>
                string.Equals(
                    r.Value.NotNull()["Type"].NotNull().GetValue<string>(),
                    "AWS::ECS::TaskDefinition",
                    StringComparison.Ordinal
                )
            )
            .Select(r =>
                r.Value.NotNull()["Properties"]
                    .NotNull()["ContainerDefinitions"]
                    .NotNull()[0]
                    .NotNull()
            )
            .ToList();

        definitions.Should().NotBeEmpty();
        foreach (var container in definitions)
            container["StopTimeout"].NotNull().GetValue<int>().Should().Be(120, Adr);
    }
}
