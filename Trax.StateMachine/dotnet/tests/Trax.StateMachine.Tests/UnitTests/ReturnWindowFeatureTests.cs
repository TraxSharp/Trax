using System.Text.Json.Nodes;
using AwesomeAssertions;
using Trax.Core.Extensions;
using Trax.StateMachine.Features;
using Trax.StateMachine.Gherkin;

namespace Trax.StateMachine.Tests.UnitTests;

/// <summary>
/// Returns close 30 days after delivery, said in the lexicon: the guard compares the delivery the server looks up for
/// the move with the time of the move. Run in memory, the scenario's clock starts at a fixed instant and the lookup
/// gives its example, unless a Given says the delivery was longer ago.
/// </summary>
public class ReturnWindowFeatureTests
{
    private const string Lexicon = """
        Version: 1

        Actor: customer "a customer"
          Any signed-in

        Machine: return
          Owned by: customer
          Started by: "has a return"

          State: Draft "is a draft"
          State: Sent  "is sent"

          Trigger: Send "sends {subject}"
            Keeps
            Guarded by: inWindow

          Guard: inWindow when lookup deliveredAt was less than 30 days ago
            Holds: "was delivered less than 30 days ago"
            Fails: "was delivered 30 days ago or more"

          Lookup: deliveredAt with Shop.Lookups.DeliveredAt, example "2025-12-20T00:00:00Z"
        """;

    private const string Feature = """
        Feature: Returns
          Background:
            Given Ada is a customer
            And Ada has a return

          Scenario: Sending a return in the window
            When Ada sends her return
            Then Ada's return is sent

          Scenario: Sending a return after the window
            Given Ada's return was delivered 30 days ago or more
            When Ada sends her return
            Then Ada is told "The return window has closed."
            And Ada's return is still a draft
        """;

    private static Glossary Read()
    {
        var reading = Gherkin.Lexicon.Read("returns.lexicon", Lexicon);
        reading.Problems.Should().BeEmpty();
        return Glossary.Read(reading.Json.NotNull());
    }

    [Test]
    public async Task The_derived_guard_compares_the_looked_up_delivery_with_the_time()
    {
        var derived = await FeatureDerivation
            .DeriveAsync(Read(), [("returns.feature", Feature)])
            .ConfigureAwait(false);

        derived.Problems.Should().BeEmpty();
        var edge = JsonNode
            .Parse(derived.Irs["return"])
            .NotNull()["transitions"]
            .NotNull()[0]
            .NotNull();
        edge["guard"].NotNull()["rule"].NotNull().GetValue<string>().Should().Be("age");
        edge["guard"].NotNull()["source"].NotNull().GetValue<string>().Should().Be("lookup");
        edge["guardMessage"]
            .NotNull()
            .GetValue<string>()
            .Should()
            .Be("The return window has closed.");
        JsonNode
            .Parse(derived.Host.NotNull())
            .NotNull()["machines"]
            .NotNull()["return"]
            .NotNull()["handlers"]
            .NotNull()["lookups"]
            .NotNull()["deliveredAt"]
            .NotNull()
            .GetValue<string>()
            .Should()
            .Be("Shop.Lookups.DeliveredAt");
    }

    [Test]
    public async Task A_return_delivered_too_long_ago_is_refused_and_stays_a_draft()
    {
        var glossary = Read();
        var derived = await FeatureDerivation
            .DeriveAsync(glossary, [("returns.feature", Feature)])
            .ConfigureAwait(false);
        derived.Problems.Should().BeEmpty();

        var report = await FeatureRun
            .RunAsync(
                glossary,
                [("returns.feature", Feature)],
                derived.Irs.ToDictionary(
                    kv => kv.Key,
                    kv => JsonNode.Parse(kv.Value).NotNull().AsObject(),
                    StringComparer.Ordinal
                ),
                HostFile.Read(derived.Host.NotNull()),
                new RunSelection(),
                dryRun: false,
                failFast: false
            )
            .ConfigureAwait(false);

        report.Scenarios.Should().HaveCount(2);
        report
            .Scenarios.Should()
            .OnlyContain(
                s => s.Status == ScenarioStatus.Passed,
                string.Join("; ", report.Scenarios.Select(s => s.Failure?.ToString()))
            );
    }
}
