using AwesomeAssertions;
using Trax.Core.Extensions;
using Trax.StateMachine.Gherkin;

namespace Trax.StateMachine.Persistence.Integration.Fixtures;

/// <summary>
/// A ticket machine derived from a lexicon whose <c>Triaging</c> state makes a decision: which team takes the ticket,
/// judged on its message alone. Written to a directory of its own, as <c>from-gherkin</c> writes one, to serve with
/// <c>ServeFeatures</c>.
/// </summary>
internal static class TicketMachines
{
    internal const string Text = """
        Version: 1

        Actor: customer "a customer"
          Any signed-in

        Decision: ticket-route "Which team should handle this support ticket?"
          About: message
          Option: Refund   "The customer wants their money back for an order." at 0.7
          Option: Escalate "An outage, a security problem or a legal threat."
          At least: 0.5

        Machine: ticket
          Owned by: customer
          Started by: "has a ticket"
          Context: message is a string
          State: New        "is new"
          State: Triaging   "is being triaged"
          State: Refunding  "is with refunds"
          State: WithPerson "is with a person"
          State: Escalated  "is escalated"
          State: Stuck      "is stuck"
          Trigger: Send "sends {message} on {subject}"
            Input: message is a string
            Sets: message

          Decides: ticket-route in Triaging
            Outcome: "the ticket goes to refunds"   when Refund
            Outcome: "the ticket is escalated"      when Escalate
            Outcome: "the triage is unsure"         when unsure
            Outcome: "the ticket cannot be triaged" when it fails
            Outcome: "the triage is called off"     when it is called off
        """;

    private static string Outcome(string outcome, string then) =>
        $"""

              Scenario: {outcome}
                When Ada sends "my order never came" on her ticket
                Then Ada's ticket is being triaged
                When {outcome}
                Then Ada's ticket {then}
            """;

    internal static readonly string Feature =
        "Feature: Triage\n  Background:\n    Given Ada is a customer\n    And Ada has a ticket\n"
        + Outcome("the ticket goes to refunds", "is with refunds")
        + Outcome("the ticket is escalated", "is escalated")
        + Outcome("the triage is unsure", "is with a person")
        + Outcome("the ticket cannot be triaged", "is stuck")
        + Outcome("the triage is called off", "is stuck");

    /// <summary>Derives the machine and writes its IR and host file to a new directory, which the caller deletes.</summary>
    internal static async Task<string> Write(string lexicon = Text)
    {
        var reading = Lexicon.Read("tickets.lexicon", lexicon);
        reading.Problems.Should().BeEmpty();
        var derived = FeatureMachines.Derive(
            reading.Glossary.NotNull(),
            [new FeatureFile("tickets.feature", Feature)]
        );
        derived.Succeeded.Should().BeTrue(string.Join('\n', derived.Problems));

        var dir = Path.Combine(Path.GetTempPath(), $"trax-tickets-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        foreach (var (id, ir) in derived.Irs)
            await File.WriteAllTextAsync(Path.Combine(dir, id + ".ir.json"), ir)
                .ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(dir, "host.json"), derived.Host)
            .ConfigureAwait(false);
        return dir;
    }
}
