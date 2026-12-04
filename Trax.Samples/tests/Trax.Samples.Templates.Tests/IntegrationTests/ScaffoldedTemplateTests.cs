using System.Globalization;
using System.Net;
using System.Net.Sockets;
using AwesomeAssertions;
using Trax.Core.Extensions;
using Trax.Samples.Templates.Tests.Utils;
using static Trax.Samples.Templates.Tests.Utils.Dotnet;

namespace Trax.Samples.Templates.Tests.IntegrationTests;

/// <summary>
/// What `dotnet new` hands a reader: each template is packed, installed into a private template
/// hive and scaffolded into a directory outside this repository, then built with warnings as
/// errors, its own test project run, and the built application started in Development (through
/// its launch profile, as `dotnet run` does) and in Production.
///
/// <para>
/// The package pins every Trax package at the version it was packed with, and
/// <see cref="ScaffoldFeed"/> packs those packages from this commit at that version, so a
/// scaffold builds and runs against the code under test.
/// </para>
///
/// <para>Enforces <c>docs/adr/0003-templates-serve-the-dashboard-only-in-development.md</c>.</para>
/// </summary>
[TestFixture]
[Property("adr", "docs/adr/0003-templates-serve-the-dashboard-only-in-development.md")]
public class ScaffoldedTemplateTests
{
    private const string Adr =
        "see docs/adr/0003-templates-serve-the-dashboard-only-in-development.md";

    private string? _workDir;
    private string? _hive;
    private readonly Dictionary<string, Task<string>> _scaffolds = new(StringComparer.Ordinal);

    [OneTimeSetUp]
    public async Task PackAndInstallTheTemplates()
    {
        // A directory with no Directory.Packages.props or Directory.Build.props above it, which
        // is where a consumer runs `dotnet new`. Its nuget.config stands in for the packages
        // being published.
        _workDir = Path.Combine(Path.GetTempPath(), "trax-template-scaffold-" + Guid.NewGuid());
        _hive = Path.Combine(_workDir.NotNull(), "hive");
        Directory.CreateDirectory(_workDir.NotNull());

        var packed = await ScaffoldFeed.Get();
        await ScaffoldFeed.WriteNuGetConfig(_workDir.NotNull(), packed).ConfigureAwait(false);
        await Run(
                _workDir.NotNull(),
                "new",
                "install",
                packed.TemplatesNupkg,
                "--debug:custom-hive",
                _hive.NotNull()
            )
            .ConfigureAwait(false);
    }

    [OneTimeTearDown]
    public void DeleteTheWorkDirectory()
    {
        if (Directory.Exists(_workDir.NotNull()))
            Directory.Delete(_workDir.NotNull(), recursive: true);
    }

    [TestCase("trax-hub")]
    [TestCase("trax-scheduler")]
    [TestCase("trax-api")]
    public async Task Scaffold_Build_HasNoWarnings(string shortName)
    {
        var dir = await Scaffold(shortName);

        var build = await Run(dir, allowFailure: true, "build", "-warnaserror", "--no-restore");

        build.ExitCode.Should().Be(0, $"a scaffolded {shortName} builds clean:\n{build.Output}");
    }

    [TestCase("trax-hub")]
    [TestCase("trax-scheduler")]
    [TestCase("trax-api")]
    public async Task Scaffold_PublishesAContainerImageNamedAfterItselfOn8080(string shortName)
    {
        var dir = await Scaffold(shortName);

        var config = await Run(
            dir,
            allowFailure: true,
            "msbuild",
            "App.csproj",
            "-t:ComputeContainerConfig",
            "-getProperty:ContainerRepository",
            "-getItem:ContainerPort"
        );

        config
            .ExitCode.Should()
            .Be(0, $"the container config of {shortName} computes:\n{config.Output}");
        using var json = System.Text.Json.JsonDocument.Parse(
            config.Output[
                config.Output.IndexOf('{', StringComparison.Ordinal)..(
                    config.Output.LastIndexOf('}') + 1
                )
            ]
        );
        json.RootElement.GetProperty("Properties")
            .GetProperty("ContainerRepository")
            .GetString()
            .Should()
            .Be("app", "the image is named after the project, lower-cased");
        json.RootElement.GetProperty("Items")
            .GetProperty("ContainerPort")
            .EnumerateArray()
            .Select(p => p.GetProperty("Identity").GetString())
            .Should()
            .Equal("8080");
    }

    [Test]
    public async Task Scaffold_Publish_CarriesTheRdsCaBundle()
    {
        // trax deploy's AWS stack connects with Root Certificate=/app/trax/rds-global-bundle.pem,
        // and -t:PublishContainer puts the publish output in /app.
        var dir = await Scaffold("trax-hub");
        // Outside the project, whose globs would otherwise pick the output up.
        var output = Path.Combine(_workDir.NotNull(), "trax-hub-publish");

        var publish = await Run(
            dir,
            allowFailure: true,
            "publish",
            "App.csproj",
            "-c",
            "Release",
            "--no-restore",
            "-o",
            output
        );

        publish.ExitCode.Should().Be(0, $"the scaffold publishes:\n{publish.Output}");
        var bundle = Path.Combine(output, "trax", "rds-global-bundle.pem");
        File.Exists(bundle)
            .Should()
            .BeTrue("Trax.Effect.Data.Postgres puts the RDS CA bundle in every app it is part of");
        (await File.ReadAllTextAsync(bundle)).Should().StartWith("-----BEGIN CERTIFICATE-----");
    }

    [TestCase("trax-hub")]
    [TestCase("trax-scheduler")]
    [TestCase("trax-api")]
    public async Task Scaffold_TestProject_Passes(string shortName)
    {
        var dir = await Scaffold(shortName);

        var test = await Run(dir, allowFailure: true, "test", Path.Combine("tests", "App.Tests"));

        test.ExitCode.Should()
            .Be(0, $"the test project a scaffolded {shortName} ships passes:\n{test.Output}");
        test.Output.Should().Contain("Passed!", "the test project has tests to run");
    }

    [TestCase("trax-hub")]
    [TestCase("trax-scheduler")]
    [TestCase("trax-api")]
    public async Task Scaffold_ByDefault_DoesNotReferenceTheAnalyzers(string shortName)
    {
        var dir = await Scaffold(shortName);

        foreach (var project in Projects(dir))
            (await File.ReadAllTextAsync(project))
                .Should()
                .NotContain(
                    "Trax.Analyzers",
                    $"a default {shortName} scaffold leaves the analyzers out"
                );
    }

    [TestCase("trax-hub")]
    [TestCase("trax-scheduler")]
    [TestCase("trax-api")]
    public async Task Scaffold_Strict_BuildsUnderTheAnalyzerProfile(string shortName)
    {
        var dir = Path.Combine(_workDir.NotNull(), shortName, "Strict", "App");
        await Run(
            _workDir.NotNull(),
            "new",
            shortName,
            "--name",
            "App",
            "--output",
            dir,
            "--strict",
            "--debug:custom-hive",
            _hive.NotNull()
        );

        foreach (var project in Projects(dir))
            (await File.ReadAllTextAsync(project))
                .Should()
                .Contain(
                    "<PackageReference Include=\"Trax.Analyzers\" PrivateAssets=\"all\" />",
                    $"{shortName} --strict references the analyzers in {Path.GetFileName(project)}"
                );
        foreach (var project in Projects(dir))
        {
            var build = await Run(dir, allowFailure: true, "build", project, "-warnaserror");
            build
                .ExitCode.Should()
                .Be(
                    0,
                    $"a {shortName} --strict scaffold builds clean under the profile:\n{build.Output}"
                );
        }
    }

    // The application and its test project.
    private static string[] Projects(string dir) =>
        [
            Path.Combine(dir, "App.csproj"),
            Path.Combine(dir, "tests", "App.Tests", "App.Tests.csproj"),
        ];

    [TestCase("trax-hub")]
    [TestCase("trax-scheduler")]
    [TestCase("trax-api")]
    public async Task Scaffold_Readme_LinksToTheDocs(string shortName)
    {
        var dir = await Scaffold(shortName);

        var readme = await File.ReadAllTextAsync(Path.Combine(dir, "README.md"));

        readme.Should().Contain("https://traxsharp.net/docs/reference/templates");
        readme
            .Should()
            .Contain("dotnet test tests/App.Tests", "the README says how to run the tests");
    }

    [TestCase("trax-hub", "/trax/dashboard/", HttpStatusCode.OK)]
    [TestCase("trax-scheduler", "/trax/dashboard/", HttpStatusCode.OK)]
    [TestCase("trax-api", "/trax/health", HttpStatusCode.OK)]
    public async Task Scaffold_DotnetRun_StartsInDevelopmentWithoutAnAddressOverride(
        string shortName,
        string path,
        HttpStatusCode expected
    )
    {
        var dir = await Scaffold(shortName);
        var url = string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{FreePort()}");

        // The launch profile sets Development; --urls only moves the port off the fixed one.
        await using var app = await Start(
            dir,
            new Dictionary<string, string>(StringComparer.Ordinal),
            "Application started",
            "run",
            "--no-build",
            "--",
            "--urls",
            url
        );

        using var http = new HttpClient();
        (await http.GetAsync(url + path))
            .StatusCode.Should()
            .Be(expected, $"dotnet run starts in Development and serves {path} ({Adr})");
        app.Output.Should().Contain("Hosting environment: Development");
        app.Output.Should()
            .NotContain(
                "Overriding address",
                "the URL has one source; appsettings.json carrying a Kestrel endpoint as well "
                    + "warns on every start"
            );
    }

    [TestCase("trax-hub", "api,scheduler", "/trax/health")]
    [TestCase("trax-scheduler", "api,scheduler", "/trax/health")]
    [TestCase("trax-api", "api", "/trax/health")]
    public async Task Scaffold_ReportsWhatItNeedsFromItsDeployment(
        string shortName,
        string roles,
        string health
    )
    {
        var dir = await Scaffold(shortName);
        var path = Path.Combine(dir, "deploy.json");

        // In Production, as trax deploy runs it, with a connection string that names no reachable server: the
        // export opens no database.
        var export = await Run(
            dir,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["ASPNETCORE_ENVIRONMENT"] = "Production",
                ["ConnectionStrings__Trax"] =
                    "Host=trax-deploy-export.invalid;Database=x;Username=x;Password=x",
            },
            allowFailure: true,
            "run",
            "--no-build",
            "--no-launch-profile",
            "--",
            "--trax-export-deploy",
            path
        );

        export.ExitCode.Should().Be(0, $"the {shortName} export runs:\n{export.Output}");
        var manifest = Trax.Effect.Configuration.Deploy.DeployManifest.Read(
            await File.ReadAllTextAsync(path)
        );
        manifest.Roles.Should().Equal(roles.Split(','));
        manifest.Database.NotNull().Provider.Should().Be("postgres");
        manifest.Endpoints.GraphQL.Should().Be("/trax/graphql");
        manifest.Endpoints.Health.Should().Be(health);
        if (manifest.Roles.Contains("api"))
            manifest
                .Endpoints.Health.Should()
                .NotBeNull(
                    "an api host is deployed behind a load balancer, which probes its health"
                );
        manifest.Endpoints.Console.Should().BeNull("the console is served only in Development");
    }

    [TestCase("trax-hub", "/trax/dashboard/", HttpStatusCode.NotFound)]
    [TestCase("trax-hub", "/trax/health", HttpStatusCode.OK)]
    [TestCase("trax-scheduler", "/trax/dashboard/", HttpStatusCode.NotFound)]
    [TestCase("trax-scheduler", "/trax/health", HttpStatusCode.OK)]
    [TestCase("trax-api", "/trax/health", HttpStatusCode.OK)]
    public async Task Scaffold_StartsInProduction_WithoutTheDevelopmentOnlyParts(
        string shortName,
        string path,
        HttpStatusCode expected
    )
    {
        var dir = await Scaffold(shortName);
        var url = string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{FreePort()}");

        await using var app = await Start(
            dir,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["ASPNETCORE_ENVIRONMENT"] = "Production",
                ["ASPNETCORE_URLS"] = url,
                ["Trax__AllowInMemory"] = "true",
            },
            "Application started",
            "run",
            "--no-build",
            "--no-launch-profile"
        );

        using var http = new HttpClient();
        (await http.GetAsync(url + path))
            .StatusCode.Should()
            .Be(
                expected,
                $"a scaffold started outside Development serves no dashboard and still starts ({Adr})"
            );
        app.Output.Should().Contain("Hosting environment: Production");
    }

    [TestCase("trax-hub")]
    [TestCase("trax-scheduler")]
    [TestCase("trax-api")]
    public async Task Scaffold_InProduction_SendsStrictTransportSecurityOverHttpsFromItsProxy(
        string shortName
    )
    {
        var dir = await Scaffold(shortName);
        var url = string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{FreePort()}");

        await using var app = await Start(
            dir,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["ASPNETCORE_ENVIRONMENT"] = "Production",
                ["ASPNETCORE_URLS"] = url,
                ["Trax__AllowInMemory"] = "true",
                // The test stands in for the load balancer that ended TLS.
                ["Trax__Proxy__KnownNetworks"] = "127.0.0.0/8",
            },
            "Application started",
            "run",
            "--no-build",
            "--no-launch-profile"
        );

        using var http = new HttpClient();
        Task<HttpResponseMessage> Get(string proto)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, url + "/trax/health");
            // UseHsts leaves out localhost and loopback addresses by name.
            request.Headers.Host = "app.example.com";
            request.Headers.Add("X-Forwarded-Proto", proto);
            return http.SendAsync(request);
        }

        using var https = await Get("https");
        https
            .Headers.TryGetValues("Strict-Transport-Security", out var hsts)
            .Should()
            .BeTrue("a request that reached the proxy over HTTPS is told to keep to HTTPS");
        hsts.NotNull().Single().Should().StartWith("max-age=");
        using var plain = await Get("http");
        plain
            .Headers.Contains("Strict-Transport-Security")
            .Should()
            .BeFalse("the header means nothing over plain HTTP");
    }

    /// <summary>
    /// Scaffolds <paramref name="shortName"/> as a project named <c>App</c>, restores and builds
    /// it, once per fixture, and returns its directory.
    /// </summary>
    private Task<string> Scaffold(string shortName)
    {
        lock (_scaffolds)
        {
            if (!_scaffolds.TryGetValue(shortName, out var scaffold))
                _scaffolds[shortName] = scaffold = ScaffoldOnce(shortName);
            return scaffold;
        }
    }

    private async Task<string> ScaffoldOnce(string shortName)
    {
        var dir = Path.Combine(_workDir.NotNull(), shortName, "App");
        await Run(
                _workDir.NotNull(),
                "new",
                shortName,
                "--name",
                "App",
                "--output",
                dir,
                "--debug:custom-hive",
                _hive.NotNull()
            )
            .ConfigureAwait(false);
        await Run(dir, "build").ConfigureAwait(false);
        return dir;
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
