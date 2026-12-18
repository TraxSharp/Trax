using AwesomeAssertions;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Trax.Core.Extensions;
using Trax.StateMachine.Gherkin;
using Trax.StateMachine.Gherkin.Reqnroll;

namespace Trax.Api.StateMachine.E2E;

/// <summary>
/// A Given on a guard that reads a lookup, run against a host: the scenario's arranger seeds what the host's own lookup
/// reads, and the host's lookup answers the move. Without an arranger the step fails and says how to register one.
/// </summary>
[TestFixture]
[NonParallelizable]
public class ArrangedLookupTests
{
    private const string Database = "trax_sm_arranged_lookup";

    private const string Glossary = """
        {
          "version": 1,
          "actors": {
            "customer": { "noun": "a customer", "anyAuthenticated": true }
          },
          "machines": {
            "l-return": {
              "ownedBy": "customer",
              "noun": "return",
              "start": "has a return",
              "initial": "Draft",
              "context": [ { "name": "note", "type": "string", "nullable": true, "constraints": [] } ],
              "states": { "Draft": "is a draft", "Sent": "is sent" },
              "triggers": {
                "Send": { "phrase": "sends {subject}", "reduce": { "reduce": "keep" }, "guard": "inWindow" }
              },
              "guards": {
                "inWindow": {
                  "holds": "was delivered less than 30 days ago",
                  "fails": "was delivered 30 days ago or more",
                  "rule": { "rule": "age", "source": "lookup", "field": "deliveredAt", "op": "lt", "value": "P30D" }
                }
              },
              "lookups": {
                "deliveredAt": {
                  "type": "Trax.Api.StateMachine.E2E.DeliveryLookup",
                  "example": "2025-12-20T00:00:00Z"
                }
              }
            }
          }
        }
        """;

    private const string Returns = """
        Feature: Returns
          Scenario: Sending a return in the window
            Given Ada is a customer
            And Ada has a return
            And Ada's return was delivered less than 30 days ago
            When Ada sends her return
            Then Ada's return is sent

          Scenario: Sending a return after the window
            Given Ada is a customer
            And Ada has a return
            And Ada's return was delivered 30 days ago or more
            When Ada sends her return
            Then Ada is told "The return window has closed."
            And Ada's return is still a draft
        """;

    private IHost? _host;
    private string? _directory;

    [OneTimeSetUp]
    public async Task Up()
    {
        var derived = FeatureMachines.Derive(
            FeatureGlossary.Read(Glossary),
            [new FeatureFile("returns.feature", Returns)]
        );
        derived.Problems.Should().BeEmpty();
        _directory = Directory.CreateTempSubdirectory("trax-arranged-lookup-").FullName;
        await File.WriteAllTextAsync(
                Path.Combine(_directory.NotNull(), "host.json"),
                derived.Host.NotNull()
            )
            .ConfigureAwait(false);
        foreach (var (id, ir) in derived.Irs)
            await File.WriteAllTextAsync(Path.Combine(_directory.NotNull(), $"{id}.ir.json"), ir)
                .ConfigureAwait(false);

        await E2EHost.RecreateDatabaseAsync(Database).ConfigureAwait(false);
        _host = await E2EHost
            .StartAsync(
                Database,
                new CountingCharge(),
                new E2EHostOptions
                {
                    Machines = o =>
                        o.ServeFeatures(_directory.NotNull(), typeof(DeliveryLookup).Assembly),
                    Services = s => s.AddSingleton<DeliveryBook>(),
                }
            )
            .ConfigureAwait(false);
    }

    [OneTimeTearDown]
    public async Task Down()
    {
        _host?.Dispose();
        await E2EHost.DropDatabaseAsync(Database);
        Directory.Delete(_directory.NotNull(), recursive: true);
    }

    [SetUp]
    public void ForgetTheDelivery() => Book.Delivered = null;

    private DeliveryBook Book => _host.NotNull().Services.GetRequiredService<DeliveryBook>();

    [TestCase("was delivered less than 30 days ago", "is sent")]
    [TestCase("was delivered 30 days ago or more", "is still a draft")]
    public async Task The_arranger_seeds_what_the_hosts_lookup_reads(string given, string then)
    {
        var arranged = new List<FeatureLookup>();
        var run = Run(
            Options()
                .Arrange(
                    "deliveredAt",
                    (scenario, lookup) =>
                    {
                        arranged.Add(lookup);
                        scenario.Services.GetRequiredService<DeliveryBook>().Delivered =
                            lookup.Value;
                        return Task.CompletedTask;
                    }
                )
        );

        await run.Step(StepKind.Given, "Ada is a customer");
        await run.Step(StepKind.Given, "Ada has a return");
        await run.Step(StepKind.Given, $"Ada's return {given}");
        await run.Step(StepKind.When, "Ada sends her return");
        if (string.Equals(then, "is still a draft", StringComparison.Ordinal))
            await run.Step(StepKind.Then, "Ada is told \"The return window has closed.\"");
        await run.Step(StepKind.Then, $"Ada's return {then}");

        var lookup = arranged.Should().ContainSingle().Which;
        lookup.Name.Should().Be("deliveredAt");
        lookup.Machine.Should().Be("l-return");
        lookup.Person.Should().Be("Ada");
        lookup.Value.Should().NotBeNull();
        Book.Delivered.Should().NotBeNull("the host's data was seeded, its lookup left as it is");
    }

    [Test]
    public async Task The_host_lookup_answers_when_nothing_arranged_it()
    {
        var run = Run(Options().Arrange("deliveredAt", (_, _) => Task.CompletedTask));

        await run.Step(StepKind.Given, "Ada is a customer");
        await run.Step(StepKind.Given, "Ada has a return");
        await run.Step(StepKind.Given, "Ada's return was delivered less than 30 days ago");
        await run.Step(StepKind.When, "Ada sends her return");

        // The arranger wrote nothing, so the host's lookup gave nothing, and the guard does not hold.
        await run.Step(StepKind.Then, "Ada is told \"The return window has closed.\"");
        await run.Step(StepKind.Then, "Ada's return is still a draft");
    }

    [Test]
    public async Task A_lookup_with_no_arranger_fails_the_step_naming_the_way_to_arrange_it()
    {
        var run = Run(Options());

        await run.Step(StepKind.Given, "Ada is a customer");
        await run.Step(StepKind.Given, "Ada has a return");
        await FluentActions
            .Awaiting(() =>
                run.Step(StepKind.Given, "Ada's return was delivered 30 days ago or more")
            )
            .Should()
            .ThrowAsync<InvalidOperationException>()
            .WithMessage("*TraxFeatureDriverOptions.Arrange(\"deliveredAt\"*");
    }

    [Test]
    public void A_lookup_arranged_twice_is_refused()
    {
        var options = Options().Arrange("deliveredAt", (_, _) => Task.CompletedTask);

        FluentActions
            .Invoking(() => options.Arrange("deliveredAt", (_, _) => Task.CompletedTask))
            .Should()
            .Throw<ArgumentException>()
            .WithMessage("*already has an arranger*");
    }

    private TraxFeatureDriverOptions Options() =>
        new()
        {
            Host = _host.NotNull().Services,
            Client = _host.NotNull().GetTestServer().CreateClient(),
            Glossary = FeatureGlossary.Read(Glossary),
            Credential = (_, _, _) =>
                new FeatureCredential(
                    new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["X-Api-Key"] = E2EHost.AliceKey,
                    }
                ),
        };

    private static HostFeatureRun Run(TraxFeatureDriverOptions options) =>
        new(
            options,
            $"lookup/{TestContext.CurrentContext.Test.Name}/{Guid.NewGuid():N}",
            machineFeature: true
        );
}
