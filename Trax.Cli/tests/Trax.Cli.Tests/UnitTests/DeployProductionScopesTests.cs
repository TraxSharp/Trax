using AwesomeAssertions;
using Trax.Cli.Commands;
using Trax.Cli.Deploy;
using Trax.Core.Extensions;

namespace Trax.Cli.Tests.UnitTests;

/// <summary>
/// Under the production profile every service says what it may reach and which secrets it reads. A service without
/// <c>egress</c> would reach any host, and one without <c>secrets</c> would be given every secret the file lists, so
/// production refuses both on every target, naming the service and the key. Aws (ECS Fargate) cannot limit egress at
/// all, so there an open service needs <c>"egress"</c> under <c>acceptUnenforced</c>. The try profile keeps the open
/// defaults. <c>trax deploy init</c> writes both keys.
/// </summary>
public class DeployProductionScopesTests
{
    private string _dir = "";

    [SetUp]
    public void SetUp() =>
        _dir = Directory.CreateTempSubdirectory("trax-production-scopes-").FullName;

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    /// <summary>
    /// <paramref name="file"/> with every service held to no egress and given every secret the file lists by name,
    /// as the production profile requires, and the egress image a development build lacks.
    /// </summary>
    internal static DeployFile Scoped(DeployFile file)
    {
        file.EgressImage = DeployEgressTests.Image;
        foreach (var service in file.Services.Values)
        {
            service.Egress ??= [];
            service.Secrets ??= [.. file.Secrets];
        }
        return file;
    }

    public static IEnumerable<string> Targets() => ["compose", "kubernetes", "podman", "eks"];

    /// <summary>A production environment on <paramref name="target"/>, under the name <c>prod</c>.</summary>
    private static DeployFile Production(string target)
    {
        var file = DeployKubernetesTests.File_();
        var env = target switch
        {
            "compose" => new DeployEnvironment { Target = DeployEnvironment.Compose },
            "kubernetes" => new DeployEnvironment
            {
                Target = DeployEnvironment.Kubernetes,
                Database = new DeployEnvironmentDatabase
                {
                    Secret = "orders-db",
                    Key = "connection",
                },
            },
            "podman" => new DeployEnvironment
            {
                Target = DeployEnvironment.Kubernetes,
                Runtime = DeployEnvironment.Podman,
                Database = new DeployEnvironmentDatabase
                {
                    Secret = "orders-db",
                    Key = "connection",
                },
            },
            "eks" => EksDeployTests.File_().Environments["staging"],
            "ecs" => AwsStackTemplateTests.File_().Environments["production"],
            _ => throw new ArgumentOutOfRangeException(nameof(target)),
        };
        env.Profile = DeployEnvironment.Production;
        if (target is "ecs")
        {
            file.Settings = ["Storefront__Origin"];
            env.Counts.Clear();
        }
        else if (target is not "compose")
            env.Settings["Auth__Authority"] = "https://issuer.example.com";
        else
            file.Settings.Clear();
        file.Environments.Clear();
        file.Environments["prod"] = env;
        foreach (var service in file.Services.Values)
        {
            service.Egress = target is "ecs" ? null : [];
            service.Secrets = [];
        }
        if (target is "ecs")
            env.AcceptUnenforced.Add(DeployEnvironment.EgressLimit);
        return file;
    }

    private static void Refused(DeployFile file, string message) =>
        FluentActions
            .Invoking(() => file.Environment("prod"))
            .Should()
            .Throw<InvalidOperationException>()
            .WithMessage($"Environment 'prod': {message}");

    [TestCaseSource(nameof(Targets))]
    [TestCase("ecs")]
    public void A_production_environment_whose_services_name_both_is_accepted(string target)
    {
        var file = Production(target);

        file.Environment("prod").Should().BeSameAs(file.Environments["prod"]);
    }

    [TestCaseSource(nameof(Targets))]
    public void Production_refuses_a_service_that_names_no_egress(string target)
    {
        var file = Production(target);
        file.Services["worker"].Egress = null;

        Refused(file, "service 'worker' names no egress*\"egress\": []*");
    }

    [TestCaseSource(nameof(Targets))]
    [TestCase("ecs")]
    public void Production_refuses_a_service_that_names_no_secrets(string target)
    {
        var file = Production(target);
        file.Services["reports"].Secrets = null;

        Refused(
            file,
            "service 'reports' names no secrets*every secret the file lists*\"secrets\"*"
        );
    }

    [TestCaseSource(nameof(Targets))]
    [TestCase("ecs")]
    public void A_service_may_leave_secrets_out_of_a_file_that_lists_none(string target)
    {
        var file = Production(target);
        file.Secrets.Clear();
        foreach (var service in file.Services.Values)
            service.Secrets = null;

        file.Environment("prod").Should().NotBeNull();
    }

    [Test]
    public void Production_on_ecs_refuses_open_egress_until_the_environment_accepts_it()
    {
        var file = Production("ecs");
        file.Environments["prod"].AcceptUnenforced.Clear();

        Refused(
            file,
            "service '*' can reach any host, and aws (ECS Fargate) cannot limit*\"egress\" under*\"acceptUnenforced\"*"
        );
    }

    [Test]
    public void Only_an_aws_environment_may_accept_open_egress()
    {
        var file = Production("kubernetes");
        file.Environments["prod"].AcceptUnenforced.Add(DeployEnvironment.EgressLimit);

        Refused(
            file,
            "acceptUnenforced names 'egress', which only aws (ECS Fargate) cannot enforce*"
        );
    }

    [TestCaseSource(nameof(Targets))]
    [TestCase("ecs")]
    public void The_try_profile_keeps_the_open_defaults(string target)
    {
        var file = Production(target);
        var env = file.Environments["prod"];
        env.Profile = DeployEnvironment.Try;
        env.AcceptUnenforced.Clear();
        env.Domain = null;
        env.HostedZoneId = null;
        if (env.Database is { Secret: not null })
            env.Database = new DeployEnvironmentDatabase { InCluster = true };
        foreach (var service in file.Services.Values)
        {
            service.Egress = null;
            service.Secrets = null;
        }

        file.Environment("prod").Should().BeSameAs(env);
    }

    [TestCase("compose")]
    [TestCase("kubernetes")]
    public async Task Init_names_empty_egress_and_secrets_for_each_service(string target)
    {
        var file = await InitAsync(target);

        foreach (var service in file.Services.Values)
        {
            service.Egress.Should().NotBeNull().And.BeEmpty();
            service.Secrets.Should().NotBeNull().And.BeEmpty();
        }
        (await File.ReadAllTextAsync(Path.Combine(_dir, DeployFile.FileName)))
            .Should()
            .Contain("\"egress\": []")
            .And.Contain("\"secrets\": []");
    }

    [Test]
    public async Task Init_for_aws_names_empty_secrets_and_no_egress_which_ecs_refuses()
    {
        var file = await InitAsync("aws");

        foreach (var service in file.Services.Values)
        {
            service.Egress.Should().BeNull();
            service.Secrets.Should().NotBeNull().And.BeEmpty();
        }
    }

    private async Task<DeployFile> InitAsync(string target)
    {
        Directory.CreateDirectory(Path.Combine(_dir, "App"));
        await File.WriteAllTextAsync(
                Path.Combine(_dir, "App/App.csproj"),
                """<Project Sdk="Microsoft.NET.Sdk.Web"><ItemGroup><PackageReference Include="Trax.Api" /></ItemGroup></Project>"""
            )
            .ConfigureAwait(false);
        var stderr = new StringWriter();
        (
            await DeployCommand
                .InitAsync(
                    _dir,
                    "orders",
                    force: false,
                    target,
                    region: null,
                    domain: null,
                    TextWriter.Null,
                    stderr
                )
                .ConfigureAwait(false)
        )
            .Should()
            .Be(0, stderr.ToString());
        return (
            await DeployFile
                .ReadAsync(Path.Combine(_dir, DeployFile.FileName))
                .ConfigureAwait(false)
        ).NotNull();
    }
}
