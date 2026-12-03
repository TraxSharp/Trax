using System.Text.Json.Nodes;
using AwesomeAssertions;
using Trax.Core.Extensions;
using Trax.StateMachine.Features;
using Trax.StateMachine.Gherkin;
using Trax.StateMachine.Persistence.FromIr;

namespace Trax.StateMachine.Tests.UnitTests;

/// <summary>
/// Machines are derived from features and a glossary, and derivation never writes a machine its own features fail
/// (ADR <c>Trax.Docs/adr/0058</c>). Each test is a way a reader could write a wrong machine or skip what it cannot
/// read; derivation answers each with a problem naming the step, or with the machine its scenarios describe.
/// </summary>
public class GherkinDerivationTests
{
    private const string Glossary = """
        {
          "version": 1,
          "actors": { "customer": { "noun": "a customer", "roles": ["customer"] } },
          "machines": {
            "order": {
              "ownedBy": "customer",
              "noun": "order",
              "start": "has an order",
              "initial": "Draft",
              "context": [
                { "name": "loaves", "type": "integer", "nullable": false, "constraints": [] },
                { "name": "note", "type": "string", "nullable": false, "constraints": [] }
              ],
              "states": { "Draft": "is a draft", "Placed": "is placed" },
              "triggers": {
                "Order": {
                  "phrase": "orders {loaves} loaves for {subject}",
                  "input": [ { "name": "loaves", "type": "integer", "nullable": false, "constraints": [] } ],
                  "reduce": { "reduce": "set", "steps": [ { "field": "loaves", "value": { "input": "loaves" } } ] }
                },
                "Note": {
                  "phrase": "notes {text} and {more} on {subject}",
                  "input": [
                    { "name": "text", "type": "string", "nullable": false, "constraints": [] },
                    { "name": "more", "type": "string", "nullable": false, "constraints": [] }
                  ]
                },
                "Place": { "phrase": "places {subject}" }
              },
              "guards": {
                "hasLoaves": {
                  "holds": "has something in it",
                  "fails": "has nothing in it",
                  "rule": { "rule": "compare", "source": "context", "field": "loaves", "op": "gt", "value": 0 }
                }
              }
            }
          }
        }
        """;

    private const string Background = """
        Feature: Ordering bread
          Background:
            Given Ada is a customer
            And Ada has an order

        """;

    private const string Placing = """
          Scenario: Ordering loaves
            When Ada orders "3" loaves for her order
            Then Ada's order is a draft

          Scenario: Placing an order with something in it
            Given Ada's order has something in it
            When Ada places her order
            Then Ada's order is placed

          Scenario: Placing an empty order
            Given Ada's order has nothing in it
            When Ada places her order
            Then Ada is told "Add something first."
            And Ada's order is still a draft
        """;

    [Test]
    public async Task The_features_derive_a_guarded_edge_with_its_refusal_and_a_machine_that_can_be_served()
    {
        var derived = await Derive(Background + Placing).ConfigureAwait(false);

        derived.Problems.Should().BeEmpty();
        var ir = JsonNode.Parse(derived.Irs["order"]).NotNull().AsObject();
        var place = ir["transitions"]
            .NotNull()
            .AsArray()
            .Single(t =>
                string.Equals(
                    t.NotNull()["trigger"].NotNull().GetValue<string>(),
                    "Place",
                    StringComparison.Ordinal
                )
            )
            .NotNull();
        place["from"].NotNull().GetValue<string>().Should().Be("Draft");
        place["to"].NotNull().GetValue<string>().Should().Be("Placed");
        place["guard"].NotNull()["field"].NotNull().GetValue<string>().Should().Be("loaves");
        place["guardMessage"].NotNull().GetValue<string>().Should().Be("Add something first.");
        var order = ir["transitions"]
            .NotNull()
            .AsArray()
            .Single(t =>
                string.Equals(
                    t.NotNull()["trigger"].NotNull().GetValue<string>(),
                    "Order",
                    StringComparison.Ordinal
                )
            )
            .NotNull();
        order["to"].NotNull().GetValue<string>().Should().Be("Draft");
        order["reduce"].Should().NotBeNull("a trigger's glossary reduction is its edges'");

        var host = HostFile.Read(derived.Host.NotNull());
        var served = IrMachines.Create(new IrMachines.Source(ir, host.Machines["order"]), []);
        served
            .ExportIr()
            .Should()
            .Be(derived.Irs["order"], "a derived machine is one the host serves as written");
    }

    [Test]
    public async Task A_typo_in_a_Given_is_a_problem_naming_the_step_not_an_edge_from_the_initial_state()
    {
        var derived = (
            await Derive(
                    Background
                        + """
                          Scenario: Placing a full order
                            Given Ada's order has somethin in it
                            When Ada places her order
                            Then Ada's order is placed
                        """
                )
                .ConfigureAwait(false)
        );

        derived.Irs.Should().BeEmpty();
        derived
            .Problems.Should()
            .ContainSingle(p => p.Line == 6)
            .Which.Message.Should()
            .Contain("has somethin in it");
    }

    [Test]
    public async Task A_refusal_message_with_no_scenario_where_the_trigger_works_is_a_problem()
    {
        var derived = (
            await Derive(
                    Background
                        + """
                          Scenario: Placing an empty order
                            Given Ada's order has nothing in it
                            When Ada places her order
                            Then Ada is told "Add something first."
                            And Ada's order is still a draft
                        """
                )
                .ConfigureAwait(false)
        );

        derived
            .Problems.Should()
            .ContainSingle()
            .Which.Message.Should()
            .Contain("no guard to give it");
    }

    [Test]
    public async Task A_step_that_leaves_a_required_input_unset_is_refused_at_derivation()
    {
        var glossary = JsonNode.Parse(Glossary).NotNull();
        glossary["machines"].NotNull()["order"].NotNull()["triggers"].NotNull()["Note"].NotNull()[
            "phrase"
        ] = "notes {text} on {subject}";

        var derived = (
            await FeatureDerivation
                .DeriveAsync(
                    Trax.StateMachine.Features.Glossary.Read(glossary.ToJsonString()),
                    [
                        (
                            "order.feature",
                            Background
                                + """
                                  Scenario: Noting
                                    When Ada notes "rye" on her order
                                    Then Ada's order is a draft
                                """
                        ),
                    ]
                )
                .ConfigureAwait(false)
        );

        derived
            .Problems.Should()
            .ContainSingle()
            .Which.Message.Should()
            .Contain("leaves 'more' unset");
    }

    [Test]
    public async Task A_value_is_read_as_its_fields_type_and_one_that_is_not_is_a_problem()
    {
        var derived = (
            await Derive(
                    Background
                        + """
                          Scenario: Ordering a word
                            When Ada orders "three" loaves for her order
                            Then Ada's order is a draft
                        """
                )
                .ConfigureAwait(false)
        );

        derived
            .Problems.Should()
            .ContainSingle()
            .Which.Message.Should()
            .Contain("\"three\" is not an integer");
    }

    [Test]
    public async Task Each_outline_row_is_its_own_scenario_identified_by_its_line()
    {
        var derived = (
            await Derive(
                    Background
                        + """
                          Scenario Outline: Ordering a number of loaves
                            When Ada orders "<n>" loaves for her order
                            Then Ada's order is a draft
                            Examples:
                              | n     |
                              | 2     |
                              | seven |
                        """
                )
                .ConfigureAwait(false)
        );

        derived
            .Problems.Should()
            .ContainSingle()
            .Which.Line.Should()
            .Be(6, "the step is reported where it is written");
        derived
            .Problems.Single()
            .Message.Should()
            .Contain("order.feature:11", "the failing row is named by its own line");
    }

    [TestCase("    Given Ada's order is a draft\n      | a |\n      | b |\n", "data table")]
    [TestCase(
        "    Given Ada's order is a draft\n      \"\"\"\n      text\n      \"\"\"\n",
        "DocString"
    )]
    [TestCase("    * Ada's order is a draft\n", "has no Given, When or Then")]
    public async Task Gherkin_derivation_cannot_read_is_refused_not_skipped(
        string step,
        string problem
    )
    {
        var derived = await Derive(Background + "  Scenario: Odd\n" + step).ConfigureAwait(false);

        derived.Problems.Should().Contain(p => p.Message.Contains(problem));
    }

    [Test]
    public async Task A_step_that_speaks_as_I_is_refused_asking_for_a_name()
    {
        var derived = (
            await Derive(
                    """
                    Feature: Ordering bread
                      Scenario: In the first person
                        Given I am a customer
                    """
                )
                .ConfigureAwait(false)
        );

        derived.Problems.Should().ContainSingle().Which.Message.Should().Contain("Name the person");
    }

    // The rule is about how a step is phrased. What a person says, quoted, is a value, and may say anything.
    [Test]
    public void A_quoted_value_in_the_first_person_is_a_value_not_the_step_speaking_as_I()
    {
        var feature =
            TicketsBackground
            + """

                  Scenario: A refund asked for in the customer's own words
                    When Ada sends "I was charged twice, I want my money back" for an order of "50" on her ticket
                    Then Ada's ticket is being triaged
                """
            + "\n";

        var (glossary, derived) = DeriveTickets(Triage + feature[TicketsBackground.Length..]);

        derived.Problems.Should().BeEmpty();
        FeatureMachines
            .Run(glossary, [new FeatureFile("tickets.feature", feature)], derived)
            .Passed.Should()
            .BeTrue();
    }

    [TestCase("When I send \"my order never came\" for an order of \"50\" on Ada's ticket")]
    [TestCase("When Ada sends \"it never came\" for an order of \"50\" on my ticket")]
    public void A_step_that_speaks_as_I_outside_its_quoted_values_is_still_refused(string step)
    {
        var feature = Triage + "\n  Scenario: In the first person\n    " + step + "\n";

        var (_, derived) = DeriveTickets(feature);

        derived
            .Problems.Should()
            .ContainSingle()
            .Which.Message.Should()
            .Contain("speaks as 'I'")
            .And.Contain("Name the person");
    }

    [Test]
    public async Task Two_scenarios_that_disagree_are_refused_naming_both()
    {
        var derived = (
            await Derive(
                    Background
                        + """
                          Scenario: Placing works
                            Given Ada's order has something in it
                            When Ada places her order
                            Then Ada's order is placed

                          Scenario: Placing is refused anyway
                            Given Ada's order has something in it
                            When Ada places her order
                            Then Ada's order is still a draft
                        """
                )
                .ConfigureAwait(false)
        );

        derived
            .Problems.Should()
            .ContainSingle()
            .Which.Message.Should()
            .Contain("order.feature:5")
            .And.Contain("no guard");
    }

    [Test]
    public async Task An_unresolved_Then_is_a_step_about_the_UI_not_a_problem()
    {
        var derived = (
            await Derive(
                    Background
                        + Placing
                        + """

                          Scenario: The basket shows the count
                            When Ada orders "2" loaves for her order
                            Then Ada's order is a draft
                            And the basket shows two loaves
                        """
                )
                .ConfigureAwait(false)
        );

        derived.Problems.Should().BeEmpty();
        derived
            .UiSteps.Should()
            .ContainSingle()
            .Which.Message.Should()
            .Be("the basket shows two loaves");
    }

    [Test]
    public async Task A_person_the_scenario_never_introduced_is_a_problem()
    {
        var derived = (
            await Derive(
                    """
                    Feature: Ordering bread
                      Scenario: Nobody said who Bo is
                        Given Bo has an order
                    """
                )
                .ConfigureAwait(false)
        );

        derived
            .Problems.Should()
            .ContainSingle()
            .Which.Message.Should()
            .Contain("never says who Bo is");
    }

    [Test]
    public async Task A_pronoun_with_no_person_in_its_step_is_a_problem()
    {
        var derived = (
            await Derive(
                    Background
                        + """
                          Scenario: Whose order
                            Then her order is a draft
                        """
                )
                .ConfigureAwait(false)
        );

        derived
            .Problems.Should()
            .ContainSingle()
            .Which.Message.Should()
            .Contain("'her' names the step's own person");
    }

    [Test]
    public async Task An_orphan_told_is_a_problem()
    {
        var derived = (
            await Derive(
                    Background
                        + """
                          Scenario: Told about nothing
                            Then Ada is told "Add something first."
                        """
                )
                .ConfigureAwait(false)
        );

        derived.Problems.Should().ContainSingle().Which.Message.Should().Contain("answers no act");
    }

    // A ticket decides which team takes it on its message alone; refunds are costly, so the order's total decides
    // whether a refund goes to the refunds team or to a person.
    private const string Tickets = """
        Version: 1

        Actor: customer "a customer"
          Any signed-in

        Decision: ticket-route "Which team should handle this support ticket?"
          About: message
          Option: Refund   "The customer wants their money back for an order." at 0.7 costly
          Option: Escalate "An outage, a security problem or a legal threat."
          At least: 0.5

        Decision: urgent "Does this ticket need an answer today?" yes or no
          About: message
          Option: Yes "A deadline today, or the customer cannot work." at 0.8
          Refuses to guess

        Machine: ticket
          Owned by: customer
          Started by: "has a ticket"
          Context: message is a string
          Context: orderTotal is a number
          State: New        "is new"
          State: Triaging   "is being triaged"
          State: Refunding  "is with refunds"
          State: WithPerson "is with a person"
          State: Escalated  "is escalated"
          State: Stuck      "is stuck"
          State: Checking   "is being checked"
          State: Urgent     "is urgent"
          State: Waiting    "is waiting"
          Trigger: Send "sends {message} for an order of {orderTotal} on {subject}"
            Input: message is a string
            Input: orderTotal is a number
            Sets: message, orderTotal
          Trigger: Check "{subject} is checked"

          Decides: ticket-route in Triaging
            Outcome: "the ticket goes to refunds"   when Refund and context orderTotal is at most 200
            Outcome: "the ticket goes to a person"  when Refund
            Outcome: "the ticket is escalated"      when Escalate
            Outcome: "the triage is unsure"         when unsure
            Outcome: "the ticket cannot be triaged" when it fails
            Outcome: "the triage is called off"     when it is called off

          Decides: urgent in Checking
            Outcome: "the ticket is urgent"    when Yes
            Outcome: "the ticket can wait"     when No
            Outcome: "the check fails"         when it fails
            Outcome: "the check is called off" when it is called off
        """;

    private static string Sent(string name, string total, string outcome, string then) =>
        $"""

              Scenario: {name}
                When Ada sends "please refund order 1234" for an order of "{total}" on her ticket
                Then Ada's ticket is being triaged
                When {outcome}
                Then Ada's ticket {then}
            """;

    private static string Checked(string outcome, string then) =>
        $"""

              Scenario: {outcome}
                Given Ada's ticket is new
                When Ada's ticket is checked
                Then Ada's ticket is being checked
                When {outcome}
                Then Ada's ticket {then}
            """;

    private const string TicketsBackground = """
        Feature: Triage
          Background:
            Given Ada is a customer
            And Ada has a ticket
        """;

    // Every outcome of both decisions, the costly answer's two among them, each driven by the order its scenario sends.
    private static readonly string Triage =
        TicketsBackground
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
        + Sent("An outage is escalated", "0", "the ticket is escalated", "is escalated")
        + Sent(
            "An unsure triage goes to a person",
            "50",
            "the triage is unsure",
            "is with a person"
        )
        + Sent("A failed triage is stuck", "50", "the ticket cannot be triaged", "is stuck")
        + Sent("A triage called off is stuck", "50", "the triage is called off", "is stuck")
        + Checked("the ticket is urgent", "is urgent")
        + Checked("the ticket can wait", "is waiting")
        + Checked("the check fails", "is stuck")
        + Checked("the check is called off", "is stuck")
        + "\n";

    private static (FeatureGlossary Glossary, DerivedMachines Derived) DeriveTickets(string feature)
    {
        var reading = Lexicon.Read("tickets.lexicon", Tickets);
        reading.Problems.Should().BeEmpty();
        var glossary = reading.Glossary.NotNull();
        return (
            glossary,
            FeatureMachines.Derive(glossary, [new FeatureFile("tickets.feature", feature)])
        );
    }

    [Test]
    public void A_decisions_outcomes_play_in_memory_each_from_the_when_that_names_it()
    {
        var (glossary, derived) = DeriveTickets(Triage);

        derived.Problems.Should().BeEmpty();
        var run = FeatureMachines.Run(
            glossary,
            [new FeatureFile("tickets.feature", Triage)],
            derived
        );
        run.Scenarios.Should().HaveCount(10);
        run.Passed.Should()
            .BeTrue(
                string.Join(
                    '\n',
                    run.Scenarios.SelectMany(s => s.Steps.Select(t => $"{s.Name}: {t}"))
                )
            );
    }

    [Test]
    public void A_costly_answer_the_order_does_not_allow_goes_to_its_fallback_not_its_outcome()
    {
        var feature =
            TicketsBackground
            + Sent("A large refund", "500", "the ticket goes to refunds", "is with refunds")
            + "\n";
        var (glossary, derived) = DeriveTickets(Triage);

        var run = FeatureMachines.Run(
            glossary,
            [new FeatureFile("tickets.feature", feature)],
            derived
        );

        run.Scenarios.Should()
            .ContainSingle()
            .Which.Status.Should()
            .Be(
                FeatureStatus.Failed,
                "an order of 500 is over the refund's limit, so it goes to a person"
            );
    }

    [Test]
    public void A_when_naming_an_outcome_the_decision_lacks_is_refused_at_its_line()
    {
        var feature =
            Triage
            + """
                  Scenario: Urgent while triaging
                    When Ada sends "my order never came" for an order of "50" on her ticket
                    Then Ada's ticket is being triaged
                    When the ticket is urgent
                    Then Ada's ticket is urgent
                """;

        var (_, derived) = DeriveTickets(feature);

        var problem = derived.Problems.Should().ContainSingle().Subject;
        problem.File.Should().Be("tickets.feature");
        problem
            .Line.Should()
            .Be(
                feature
                    .Split('\n')
                    .ToList()
                    .FindLastIndex(l =>
                        l.Contains("When the ticket is urgent", StringComparison.Ordinal)
                    ) + 1
            );
        problem.Message.Should().Contain("ticket-route").And.Contain("the ticket goes to refunds");
    }

    [Test]
    public void A_decision_outcome_no_scenario_shows_is_a_problem_at_its_line_in_the_lexicon()
    {
        var feature = Triage.Replace(
            Sent("An outage is escalated", "0", "the ticket is escalated", "is escalated"),
            "",
            StringComparison.Ordinal
        );

        var (_, derived) = DeriveTickets(feature);

        var problem = derived.Problems.Should().ContainSingle().Subject;
        problem.File.Should().Be("tickets.lexicon");
        problem
            .Line.Should()
            .Be(
                Tickets
                    .Split('\n')
                    .ToList()
                    .FindIndex(l =>
                        l.Contains("\"the ticket is escalated\"", StringComparison.Ordinal)
                    ) + 1
            );
        problem.Message.Should().Contain("the ticket is escalated");
    }

    private static async Task<Derived> Derive(string feature) =>
        (
            await FeatureDerivation
                .DeriveAsync(
                    Trax.StateMachine.Features.Glossary.Read(Glossary),
                    [("order.feature", feature)]
                )
                .ConfigureAwait(false)
        );
}
