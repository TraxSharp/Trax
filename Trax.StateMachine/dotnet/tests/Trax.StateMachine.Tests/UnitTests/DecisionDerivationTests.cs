using System.Text.Json.Nodes;
using AwesomeAssertions;
using Trax.Core.Extensions;
using Trax.StateMachine.Features;
using Trax.StateMachine.Gherkin;

namespace Trax.StateMachine.Tests.UnitTests;

/// <summary>
/// A lexicon declares a decision a machine makes, and derivation writes it where only the server reads it: the host
/// file's invoke of the library train that asks it carries the question, the answers, their descriptions and bars, and
/// the client IR sees a state with outcomes, naming an answer only where an outcome's rule does.
/// </summary>
public class DecisionDerivationTests
{
    private const string Tickets = """
        Version: 1

        Actor: customer "a customer"
          Any signed-in

        Decision: ticket-route "Which team should handle this support ticket?"
          About: message
          Option: Refund    "The customer wants their money back for an order." at 0.7 costly
          Option: Escalate  "An outage, a security problem or a legal threat."
          Option: SelfServe "A how-to question the help centre already answers."
          At least: 0.5
          Eval: at least 0.9
          Decided by: support-model

        Decision: urgent "Does this ticket need an answer today?" yes or no
          About: message
          Option: Yes "A deadline today, or the customer cannot work." at 0.8
          Refuses to guess

        Decision: priority "How soon does this ticket need an answer?" on a scale
          About: message
          Level: Low    "It can wait a week."
          Level: Normal "It wants an answer this week."
          Level: High   "It wants an answer today."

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
          State: Answered   "is answered"
          State: Stuck      "is stuck"
          State: Checking   "is being checked"
          State: Urgent     "is urgent"
          State: Waiting    "is waiting"
          State: Ranking    "is being ranked"
          State: Ranked     "is ranked"
          Trigger: Send "sends {message} for an order of {orderTotal} on {subject}"
            Input: message is a string
            Input: orderTotal is a number
            Sets: message, orderTotal

          Decides: ticket-route in Triaging
            Outcome: "the ticket goes to refunds"   when Refund and context orderTotal is at most 200
            Outcome: "the ticket goes to a person"  when Refund
            Outcome: "the ticket is escalated"      when Escalate
            Outcome: "the ticket gets an article"   when SelfServe
            Outcome: "the triage is unsure"         when unsure
            Outcome: "the ticket cannot be triaged" when it fails
            Outcome: "the triage is called off"     when it is called off

          Decides: urgent in Checking
            Outcome: "the ticket is urgent"    when Yes
            Outcome: "the ticket can wait"     when No
            Outcome: "the check fails"         when it fails
            Outcome: "the check is called off" when it is called off

          Decides: priority in Ranking
            Outcome: "the ticket is ranked low"  when Low or Normal
            Outcome: "the ticket is ranked high" when High
            Outcome: "the ranking is unsure"     when unsure
            Outcome: "the ranking fails"         when it fails
            Outcome: "the ranking is called off" when it is called off
        """;

    private static string Scenario(string from, string outcome, string then) =>
        $"""
              Scenario: {outcome}
                Given Ada's ticket {from}
                When {outcome}
                Then Ada's ticket {then}

            """;

    // Every outcome, each shown by a scenario, as a decision's must be: the costly answer's fallback by an order over
    // its limit, which only sending one sets up.
    private static readonly string Feature =
        """
            Feature: Triage
              Background:
                Given Ada is a customer
                And Ada has a ticket

            """
        + Scenario("is being triaged", "the ticket goes to refunds", "is with refunds")
        + """
              Scenario: A refund over the limit goes to a person
                Given Ada's ticket is new
                When Ada sends "please refund order 1234" for an order of "500" on her ticket
                Then Ada's ticket is being triaged
                When the ticket goes to a person
                Then Ada's ticket is with a person

            """
        + Scenario("is being triaged", "the ticket is escalated", "is escalated")
        + Scenario("is being triaged", "the ticket gets an article", "is answered")
        + Scenario("is being triaged", "the triage is unsure", "is with a person")
        + Scenario("is being triaged", "the ticket cannot be triaged", "is stuck")
        + Scenario("is being triaged", "the triage is called off", "is stuck")
        + Scenario("is being checked", "the ticket is urgent", "is urgent")
        + Scenario("is being checked", "the ticket can wait", "is waiting")
        + Scenario("is being checked", "the check fails", "is stuck")
        + Scenario("is being checked", "the check is called off", "is stuck")
        + Scenario("is being ranked", "the ticket is ranked low", "is ranked")
        + Scenario("is being ranked", "the ticket is ranked high", "is ranked")
        + Scenario("is being ranked", "the ranking is unsure", "is ranked")
        + Scenario("is being ranked", "the ranking fails", "is stuck")
        + Scenario("is being ranked", "the ranking is called off", "is stuck");

    private static DerivedMachines Derive(string lexicon)
    {
        var reading = Lexicon.Read("tickets.lexicon", lexicon);
        reading.Problems.Should().BeEmpty();
        return FeatureMachines.Derive(
            reading.Glossary.NotNull(),
            [new FeatureFile("tickets.feature", Feature)]
        );
    }

    [Test]
    public void The_glossary_holds_a_choice_a_yes_or_no_and_a_score()
    {
        var reading = Lexicon.Read("tickets.lexicon", Tickets);

        reading.Problems.Should().BeEmpty();
        JsonNode
            .Parse(reading.Json.NotNull())
            .NotNull()["decisions"]
            .NotNull()
            .AsObject()
            .Select(d => d.Key)
            .Should()
            .Equal("ticket-route", "urgent", "priority");
    }

    [Test]
    public void The_ir_holds_no_question_no_description_and_no_decider()
    {
        var derived = Derive(Tickets);

        derived.Problems.Should().BeEmpty();
        var ir = derived.Irs["ticket"];
        foreach (
            var words in new[]
            {
                "Which team should handle",
                "money back",
                "Does this ticket need",
                "It can wait a week",
                "support-model",
            }
        )
            ir.Should()
                .NotContain(
                    words,
                    "the question, the descriptions and the decider stay on the server"
                );
        ir.Should().Contain("\"Refund\"", "an outcome's rule names the answer it takes");
    }

    [Test]
    public void The_host_file_carries_each_decision_on_the_invoke_of_the_train_that_asks_it()
    {
        var derived = Derive(Tickets);

        derived.Problems.Should().BeEmpty();
        var host = JsonNode.Parse(derived.Host.NotNull()).NotNull();
        var invokes = host["machines"].NotNull()["ticket"].NotNull()["invokes"].NotNull();
        var route = invokes["Triaging"].NotNull();
        route["train"].NotNull().GetValue<string>().Should().Be(DeclaredDecision.Train);
        JsonNode
            .DeepEquals(route["input"], JsonNode.Parse("""{ "about": "message" }"""))
            .Should()
            .BeTrue("the decider is given the judged field and nothing else");
        JsonNode
            .DeepEquals(
                route["decision"],
                JsonNode.Parse(
                    """
                    {
                      "name": "ticket-route",
                      "question": "Which team should handle this support ticket?",
                      "kind": "choice",
                      "about": "message",
                      "options": [
                        { "name": "Refund", "description": "The customer wants their money back for an order.", "atLeast": 0.7, "costly": true },
                        { "name": "Escalate", "description": "An outage, a security problem or a legal threat." },
                        { "name": "SelfServe", "description": "A how-to question the help centre already answers." }
                      ],
                      "atLeast": 0.5,
                      "eval": { "atLeast": 0.9 },
                      "decider": "support-model"
                    }
                    """
                )
            )
            .Should()
            .BeTrue($"the host file carries the decision as declared, not {route["decision"]}");
        HostFile
            .Read(derived.Host.NotNull())
            .Machines["ticket"]
            .Invokes["Triaging"]
            .Decision.NotNull()
            .Name.Should()
            .Be("ticket-route");
    }

    [Test]
    public void The_host_file_carries_a_yes_or_no_and_a_score_as_declared()
    {
        var derived = Derive(Tickets);

        derived.Problems.Should().BeEmpty();
        var invokes = JsonNode
            .Parse(derived.Host.NotNull())
            .NotNull()["machines"]
            .NotNull()["ticket"]
            .NotNull()["invokes"]
            .NotNull();
        var urgent = invokes["Checking"].NotNull()["decision"].NotNull();
        urgent["kind"].NotNull().GetValue<string>().Should().Be("yesNo");
        urgent["refusesToGuess"].NotNull().GetValue<bool>().Should().BeTrue();
        urgent["decider"].NotNull().GetValue<string>().Should().Be("default");
        invokes["Ranking"]
            .NotNull()["decision"]
            .NotNull()["options"]
            .NotNull()
            .AsArray()
            .Select(o => o.NotNull()["name"].NotNull().GetValue<string>())
            .Should()
            .Equal(["Low", "Normal", "High"], "a score's levels keep their order, lowest first");
    }

    [Test]
    public void Rewording_a_decision_leaves_the_ir_alone_and_renaming_an_answer_changes_it()
    {
        var ir = Derive(Tickets).Irs["ticket"];

        var reworded = Derive(
            Tickets
                .Replace(
                    "Which team should handle this support ticket?",
                    "Who should pick this ticket up?",
                    StringComparison.Ordinal
                )
                .Replace("their money back", "a refund", StringComparison.Ordinal)
                .Replace("at 0.7 costly", "at 0.9 costly", StringComparison.Ordinal)
        );
        var renamed = Derive(
            Tickets
                .Replace("Option: Escalate ", "Option: Urgently ", StringComparison.Ordinal)
                .Replace("when Escalate", "when Urgently", StringComparison.Ordinal)
        );

        reworded.Problems.Should().BeEmpty();
        reworded.Irs["ticket"].Should().Be(ir, "the words and the bars are the server's");
        renamed.Problems.Should().BeEmpty();
        renamed.Irs["ticket"].Should().NotBe(ir, "an outcome's rule names the answer it takes");
    }

    [Test]
    public void An_in_memory_run_answers_each_outcome_with_the_answer_it_takes()
    {
        var glossary = Glossary.Read(Lexicon.Read("tickets.lexicon", Tickets).Json.NotNull());

        var examples = glossary.Machines["ticket"].Invokes["Triaging"].Examples;

        examples["the ticket goes to refunds"]
            ["choice"]
            .NotNull()
            .GetValue<string>()
            .Should()
            .Be("Refund");
        examples["the triage is unsure"]
            ["choice"]
            .Should()
            .BeNull("an unsure decider gives no answer");
        examples.Should().NotContainKey("the ticket cannot be triaged");
    }
}
