using System.Text.Json.Nodes;
using AwesomeAssertions;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Trax.Core.Extensions;
using Trax.StateMachine.Features;
using Trax.StateMachine.Gherkin;
using Trax.StateMachine.Gherkin.Reqnroll;
using Trax.StateMachine.Persistence.FromIr;
using DecisionAnswer = Trax.Core.Decisions.Answer;

namespace Trax.Api.StateMachine.E2E;

/// <summary>
/// A scenario that reaches a decision runs against a host with no model: the host registers the bindings' decider,
/// which holds the asking until the scenario's When names the outcome and answers with the answer that outcome takes.
/// So the features check the routing on the host as they do in memory: a refund, an unsure answer, a failure, and a
/// costly refund over the order's limit, which the host's own rule sends to a person.
/// </summary>
[TestFixture]
[NonParallelizable]
public class DecisionScenarioTests
{
    private const string Database = "trax_sm_decision_scenarios";

    private const string Tickets = """
        Version: 1

        Actor: customer "a customer"
          Any signed-in

        Decision: ticket-route "Which team should handle this support ticket?"
          About: message
          Option: Refund   "The customer wants their money back for an order." at 0.7 costly
          Option: Escalate "An outage, a security problem or a legal threat."
          At least: 0.5

        Machine: complaint
          Owned by: customer
          Started by: "has a complaint"
          Context: message is a string
          Context: orderTotal is a number
          State: New        "is new"
          State: Triaging   "is being triaged"
          State: Refunding  "is with refunds"
          State: WithPerson "is with a person"
          State: Escalated  "is escalated"
          State: Stuck      "is stuck"
          Trigger: Send "sends {message} for an order of {orderTotal} on {subject}"
            Input: message is a string
            Input: orderTotal is a number
            Sets: message, orderTotal

          Decides: ticket-route in Triaging
            Outcome: "the ticket goes to refunds"   when Refund and context orderTotal is at most 200
            Outcome: "the ticket goes to a person"  when Refund
            Outcome: "the ticket is escalated"      when Escalate
            Outcome: "the triage is unsure"         when unsure
            Outcome: "the ticket cannot be triaged" when it fails
            Outcome: "the triage is called off"     when it is called off
        """;

    private static string Sent(string name, string total, string outcome, string then) =>
        $"""

              Scenario: {name}
                When Ada sends "please refund order 1234" for an order of "{total}" on her complaint
                Then Ada's complaint is being triaged
                When {outcome}
                Then Ada's complaint {then}
            """;

    // The scenarios a host runs, and the one only memory can (a decision is called off only when the host cancels its
    // run), which derivation still needs to see every outcome routed.
    private static readonly string OnTheHost =
        "Feature: Triage\n  Background:\n    Given Ada is a customer\n    And Ada has a complaint\n"
        + Sent(
            "A small refund goes to refunds",
            "50",
            "the ticket goes to refunds",
            "is with refunds"
        )
        + Sent(
            "A refund over the limit goes to a person",
            "500",
            "the ticket goes to a person",
            "is with a person"
        )
        + Sent(
            "An unsure triage goes to a person",
            "50",
            "the triage is unsure",
            "is with a person"
        )
        + Sent("A failed triage is stuck", "50", "the ticket cannot be triaged", "is stuck")
        + Sent("An outage is escalated", "0", "the ticket is escalated", "is escalated")
        + "\n";

    private static readonly string InMemoryOnly =
        "Feature: Calling off\n  Background:\n    Given Ada is a customer\n    And Ada has a complaint\n"
        + Sent("A triage called off is stuck", "50", "the triage is called off", "is stuck")
        + "\n";

    private IHost? _host;
    private FeatureGlossary? _glossary;
    private string? _directory;

    [OneTimeSetUp]
    public async Task Up()
    {
        var reading = Lexicon.Read("tickets.lexicon", Tickets);
        reading.Problems.Should().BeEmpty();
        _glossary = reading.Glossary.NotNull();
        var derived = FeatureMachines.Derive(
            _glossary,
            [
                new FeatureFile("triage.feature", OnTheHost),
                new FeatureFile("calling-off.feature", InMemoryOnly),
            ]
        );
        derived.Succeeded.Should().BeTrue(string.Join('\n', derived.Problems));

        _directory = Directory.CreateTempSubdirectory("trax-decisions-").FullName;
        await File.WriteAllTextAsync(Path.Combine(_directory, "host.json"), derived.Host);
        foreach (var (id, ir) in derived.Irs)
            await File.WriteAllTextAsync(Path.Combine(_directory, $"{id}.ir.json"), ir);

        await E2EHost.RecreateDatabaseAsync(Database);
        _host = await E2EHost.StartAsync(
            Database,
            new CountingCharge(),
            new E2EHostOptions
            {
                Machines = o =>
                {
                    o.ServeFeatures(_directory.NotNull());
                    o.InvokeOutcomeSweepInterval = TimeSpan.FromMilliseconds(250);
                    o.InvokeOutcomeSweepIntervalWhileListening = TimeSpan.FromMilliseconds(250);
                },
                RunInvokedTrains = true,
                // No model: the bindings' decider answers every decision the features reach.
                Services = s => s.AddKeyedSingleton("default", TraxFeatures.Decider),
            }
        );
    }

    [OneTimeTearDown]
    public async Task Down()
    {
        _host?.Dispose();
        await E2EHost.DropDatabaseAsync(Database);
        if (_directory is not null)
            Directory.Delete(_directory, recursive: true);
    }

    [Test]
    public async Task Every_outcome_a_host_can_take_plays_from_the_when_that_names_it()
    {
        var (scenarios, problems) = FeatureFiles.Parse([("triage.feature", OnTheHost)]);
        problems.Should().BeEmpty();
        var glossary = _glossary.NotNull().Inner;
        var resolver = new StepResolver(glossary);
        foreach (var scenario in scenarios)
        {
            using var driver = Driver(scenario.Name);
            var result = await ScenarioRunner.Run(
                Walk.Run(scenario, glossary, resolver),
                glossary,
                driver
            );

            result.Status.Should().Be(ScenarioStatus.Passed, Show(result));
        }
    }

    [Test]
    public async Task A_refund_the_order_does_not_allow_goes_to_a_person_and_fails_a_then_that_says_refunds()
    {
        var feature =
            "Feature: Triage\n  Background:\n    Given Ada is a customer\n    And Ada has a complaint\n"
            + Sent("A large refund", "500", "the ticket goes to refunds", "is with refunds")
            + "\n";
        var (scenarios, _) = FeatureFiles.Parse([("large.feature", feature)]);
        var glossary = _glossary.NotNull().Inner;
        using var driver = Driver("large");

        var result = await ScenarioRunner.Run(
            Walk.Run(scenarios[0], glossary, new StepResolver(glossary)),
            glossary,
            driver
        );

        result.Status.Should().Be(ScenarioStatus.Failed, Show(result));
        result
            .Failure.NotNull()
            .Message.Should()
            .Contain(
                "WithPerson",
                "the host's rule on the order's total sent the refund to a person"
            );
    }

    [Test]
    public async Task A_decision_answered_from_another_source_is_asked_once_with_the_judged_text()
    {
        var recorded = new RecordedAnswers(new Trax.Core.Decisions.ChoiceAnswer("Escalate", 0.9));
        var (scenarios, _) = FeatureFiles.Parse([("triage.feature", OnTheHost)]);
        var escalated = scenarios.Single(s =>
            string.Equals(s.Name, "An outage is escalated", StringComparison.Ordinal)
        );
        var glossary = _glossary.NotNull().Inner;
        using var driver = Driver(escalated.Name, o => o.Answers("ticket-route", recorded));

        var result = await ScenarioRunner.Run(
            Walk.Run(escalated, glossary, new StepResolver(glossary)),
            glossary,
            driver
        );

        result.Status.Should().Be(ScenarioStatus.Passed, Show(result));
        var asking = recorded.Asked.Should().ContainSingle().Subject;
        asking.Decision.Should().Be("ticket-route");
        asking.Scenario.Should().Be("An outage is escalated");
        asking.Occurrence.Should().Be(1);
        asking
            .About.Should()
            .Be("please refund order 1234", "the source is given what the decider judges");
        asking.Outcome.Should().Be("the ticket is escalated");
        asking.Choice.Should().Be("Escalate");
    }

    [Test]
    public async Task A_decision_called_off_is_refused_on_the_host_naming_the_outcome()
    {
        var (scenarios, _) = FeatureFiles.Parse([("calling-off.feature", InMemoryOnly)]);
        var glossary = _glossary.NotNull().Inner;
        using var driver = Driver("called off");

        var run = async () =>
            await ScenarioRunner
                .Run(Walk.Run(scenarios[0], glossary, new StepResolver(glossary)), glossary, driver)
                .ConfigureAwait(false);

        await run.Should()
            .ThrowAsync<InvalidOperationException>()
            .WithMessage("*the triage is called off*in memory*");
    }

    private HostDriver Driver(string scenario, Action<TraxFeatureDriverOptions>? configure = null)
    {
        var options = new TraxFeatureDriverOptions
        {
            Host = _host.NotNull().Services,
            Client = _host.NotNull().GetTestServer().CreateClient(),
            Glossary = _glossary.NotNull(),
            Slack = TimeSpan.FromSeconds(15),
            Credential = (_, _, _) =>
                new FeatureCredential(
                    new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["X-Api-Key"] = E2EHost.AliceKey,
                    }
                ),
        };
        configure?.Invoke(options);
        return new HostDriver(options, _glossary.NotNull().Inner, scenario, "Triage", scenario);
    }

    private static string Show(ScenarioResult result) =>
        $"{result.Scenario.Name}: "
        + string.Join("; ", result.Steps.Select(s => $"{s.Step.Text} {s.Status} {s.Message}"));

    // A source that answers one decision with what a recording says, whatever the When names.
    private sealed class RecordedAnswers(DecisionAnswer answer) : IFeatureAnswers
    {
        public List<FeatureAsking> Asked { get; } = [];

        public ValueTask<DecisionAnswer?> Answer(
            FeatureAsking asking,
            CancellationToken cancellationToken
        )
        {
            Asked.Add(asking);
            return ValueTask.FromResult<DecisionAnswer?>(answer);
        }
    }
}
