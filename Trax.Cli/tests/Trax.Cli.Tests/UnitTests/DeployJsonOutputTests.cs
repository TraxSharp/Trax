using System.Text.Json.Nodes;
using AwesomeAssertions;
using Trax.Cli.Commands;
using Trax.Cli.Deploy;
using Trax.Cli.Deploy.Aws;
using Trax.Cli.Deploy.Kubernetes;
using Trax.Core.Extensions;

namespace Trax.Cli.Tests.UnitTests;

/// <summary>
/// <c>trax deploy plan --json</c> and <c>status --json</c> print one JSON object on stdout, of a fixed shape, and
/// everything else on stderr, so an agent reads a rollout's state without parsing prose. Exit 0 when the command ran,
/// whatever it found; 1 when it was refused, with nothing on stdout.
/// </summary>
public class DeployJsonOutputTests
{
    private string _dir = "";
    private KubernetesDeployerTests.FakeCluster _cluster = new();

    [SetUp]
    public void SetUp()
    {
        _dir = Directory.CreateTempSubdirectory("trax-deploy-json-").FullName;
        foreach (
            var project in new[]
            {
                "Orders/Orders.csproj",
                "Orders.Worker/Orders.Worker.csproj",
                "Orders.Reports/Orders.Reports.csproj",
            }
        )
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(_dir, project)).NotNull());
            File.WriteAllText(Path.Combine(_dir, project), "<Project />");
        }
        _cluster = new KubernetesDeployerTests.FakeCluster
        {
            Namespace = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [KubernetesTarget.AppLabel] = "orders",
            },
        };
        DeployKubernetesCommands.Client = () => _cluster;
    }

    [TearDown]
    public void TearDown()
    {
        DeployKubernetesCommands.Client = () =>
            new KubernetesDeployClient(DeployKubernetesCommands.Clock);
        DeployAwsCommands.Client = region => new AwsDeployClient(region, DeployAwsCommands.Clock);
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    private async Task<string> WriteAsync(DeployFile file)
    {
        var path = Path.Combine(_dir, DeployFile.FileName);
        await File.WriteAllTextAsync(path, file.Write()).ConfigureAwait(false);
        return path;
    }

    private static string[] Keys(JsonNode? node) =>
        [.. node.NotNull().AsObject().Select(p => p.Key)];

    [Test]
    public async Task Status_json_on_kubernetes_lists_each_workload()
    {
        var path = await WriteAsync(DeployKubernetesTests.File_());
        _cluster.Workloads.Add(
            new KubernetesWorkloadState("Deployment", "hub", 1, 1, "orders-hub:1")
        );
        _cluster.Workloads.Add(
            new KubernetesWorkloadState("Deployment", "worker", 1, 3, "orders-worker:1")
        );
        using var stdout = new StringWriter();

        var exit = await DeployAwsCommands.StatusAsync(
            path,
            "staging",
            stdout,
            TextWriter.Null,
            CancellationToken.None,
            json: true
        );

        exit.Should().Be(0);
        var report = JsonNode.Parse(stdout.ToString()).NotNull();
        Keys(report)
            .Should()
            .Equal(
                "environment",
                "target",
                "deployed",
                "url",
                "namespace",
                "context",
                "stacks",
                "services"
            );
        report["environment"].NotNull().GetValue<string>().Should().Be("staging");
        report["target"].NotNull().GetValue<string>().Should().Be("kubernetes");
        report["deployed"].NotNull().GetValue<bool>().Should().BeTrue();
        report["namespace"].NotNull().GetValue<string>().Should().Be("orders-staging");
        report["context"].NotNull().GetValue<string>().Should().Be("kind-test");
        report["url"].Should().BeNull();
        var worker = report["services"].NotNull()[1].NotNull();
        Keys(worker)
            .Should()
            .Equal(
                "name",
                "desired",
                "ready",
                "pending",
                "rollout",
                "taskDefinition",
                "kind",
                "image"
            );
        worker["name"].NotNull().GetValue<string>().Should().Be("worker");
        worker["desired"].NotNull().GetValue<int>().Should().Be(3);
        worker["ready"].NotNull().GetValue<int>().Should().Be(1);
        worker["image"].NotNull().GetValue<string>().Should().Be("orders-worker:1");
    }

    [Test]
    public async Task Status_json_of_a_namespace_that_does_not_exist_is_not_deployed()
    {
        var path = await WriteAsync(DeployKubernetesTests.File_());
        _cluster.Namespace = null;
        using var stdout = new StringWriter();

        var exit = await DeployAwsCommands.StatusAsync(
            path,
            "staging",
            stdout,
            TextWriter.Null,
            CancellationToken.None,
            json: true
        );

        exit.Should().Be(0);
        var report = JsonNode.Parse(stdout.ToString()).NotNull();
        report["deployed"].NotNull().GetValue<bool>().Should().BeFalse();
        report["services"].NotNull().AsArray().Should().BeEmpty();
    }

    [Test]
    public async Task Status_json_on_aws_gives_the_stacks_the_address_and_each_service()
    {
        var path = await WriteAsync(AwsStackTemplateTests.File_(DeployEnvironment.Try));
        var aws = new AwsDeployerTests.FakeAws
        {
            Existing = AwsDeployerTests.FakeAws.Running(),
            Foundation = AwsDeployerTests.FakeAws.FoundationRunning(),
        };
        aws.Services.Add(new AwsServiceState("orders-hub", 1, 1, 0, "COMPLETED", "hub-td:4"));
        DeployAwsCommands.Client = _ => aws;
        using var stdout = new StringWriter();

        var exit = await DeployAwsCommands.StatusAsync(
            path,
            "production",
            stdout,
            TextWriter.Null,
            CancellationToken.None,
            json: true
        );

        exit.Should().Be(0);
        var report = JsonNode.Parse(stdout.ToString()).NotNull();
        report["target"].NotNull().GetValue<string>().Should().Be("aws");
        report["deployed"].NotNull().GetValue<bool>().Should().BeTrue();
        report["url"].NotNull().GetValue<string>().Should().Be("https://orders.example.com");
        report["stacks"]
            .NotNull()
            .AsArray()
            .Select(s => s.NotNull()["name"].NotNull().GetValue<string>())
            .Should()
            .Equal("orders-production-base", "orders-production");
        var hub = report["services"].NotNull()[0].NotNull();
        hub["rollout"].NotNull().GetValue<string>().Should().Be("COMPLETED");
        hub["taskDefinition"].NotNull().GetValue<string>().Should().Be("hub-td:4");
        hub["pending"].NotNull().GetValue<int>().Should().Be(0);
        hub["image"].Should().BeNull();
    }

    [Test]
    public async Task Plan_json_holds_stdout_to_one_object_and_names_each_file_and_object()
    {
        var path = await WriteAsync(DeployKubernetesTests.File_());
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        var exit = await DeployAwsCommands.PlanAsync(
            path,
            "staging",
            new DeployKubernetesTests.Exporter(DeployKubernetesTests.Exports(), _dir),
            stdout,
            stderr,
            CancellationToken.None,
            json: true
        );

        exit.Should().Be(0, stderr.ToString());
        var report = JsonNode.Parse(stdout.ToString()).NotNull();
        Keys(report).Should().Equal("environment", "target", "files", "objects");
        report["target"].NotNull().GetValue<string>().Should().Be("kubernetes");
        var files = report["files"]
            .NotNull()
            .AsArray()
            .Select(f => f.NotNull().GetValue<string>())
            .ToList();
        files.Should().Contain(f => f.EndsWith("08-deployment-hub.yaml", StringComparison.Ordinal));
        files.Should().OnlyContain(f => File.Exists(f));
        report["objects"]
            .NotNull()
            .AsArray()
            .Should()
            .Contain(o =>
                string.Equals(
                    o.NotNull()["kind"].NotNull().GetValue<string>(),
                    "Deployment",
                    StringComparison.Ordinal
                )
                && string.Equals(
                    o.NotNull()["name"].NotNull().GetValue<string>(),
                    "hub",
                    StringComparison.Ordinal
                )
            );
        stderr.ToString().Should().Contain("Wrote ");
    }

    [Test]
    public async Task A_refused_status_writes_nothing_on_stdout_and_exits_1()
    {
        var file = DeployKubernetesTests.File_();
        file.Environments["local"] = new DeployEnvironment
        {
            Target = DeployEnvironment.Compose,
            Profile = DeployEnvironment.Try,
        };
        var path = await WriteAsync(file);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        var exit = await DeployAwsCommands.StatusAsync(
            path,
            "local",
            stdout,
            stderr,
            CancellationToken.None,
            json: true
        );

        exit.Should().Be(1);
        stdout.ToString().Should().BeEmpty();
        stderr.ToString().Should().NotBeEmpty();
    }
}
