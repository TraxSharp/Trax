using System.Text.Json.Nodes;
using AwesomeAssertions;
using Trax.Core.Extensions;
using Trax.StateMachine.Features;
using Trax.StateMachine.Gherkin;

namespace Trax.StateMachine.Tests.UnitTests;

/// <summary>
/// <c>Read by:</c> names the actors whose people read every owner's instances. Derivation writes their roles as the
/// host file's <c>readBy</c> and a line of the access report, and a view shows such a person every owner's instances,
/// in a scenario as on the host. Without the line a view shows a person only their own.
/// </summary>
public class ReadByFeatureTests
{
    private const string Lexicon = """
        Version: 1

        Actor: customer "a customer"
          Roles: customer
        Actor: staff "a staff member"
          Roles: staff

        Machine: return
          Owned by: customer
          Read by: staff
          Started by: "has a return"

          State: Draft "is a draft"
          State: Sent  "is sent"

          Trigger: Send "sends {subject}"

        View: "returns"
          Reads: return
          Field: status from return's state
        """;

    private const string Feature = """
        Feature: Returns
          Background:
            Given Ada is a customer
            And Bo is a staff member
            And Ada has a return

          Scenario: Staff see a customer's return
            When Ada sends her return
            Then Ada's return is sent
            And Bo's returns show status "Sent"
        """;

    private static Glossary Read(string lexicon)
    {
        var reading = Gherkin.Lexicon.Read("returns.lexicon", lexicon);
        reading.Problems.Should().BeEmpty();
        return Glossary.Read(reading.Json.NotNull());
    }

    private static Task<Derived> Derive(Glossary glossary) =>
        FeatureDerivation.DeriveAsync(glossary, [("returns.feature", Feature)]);

    [Test]
    public async Task The_readers_roles_are_the_host_files_readBy_and_a_line_of_the_report()
    {
        var derived = await Derive(Read(Lexicon)).ConfigureAwait(false);

        derived.Problems.Should().BeEmpty();
        var readBy = JsonNode
            .Parse(derived.Host.NotNull())
            .NotNull()["machines"]
            .NotNull()["return"]
            .NotNull()["readBy"]
            .NotNull();
        readBy.ToJsonString().Should().Be("""{"roles":[["staff"]]}""");
        derived.Access.NotNull().Should().Contain("return read by: staff\n");
    }

    [Test]
    public async Task A_reader_sees_every_owners_instances_in_a_view_run_in_memory()
    {
        var glossary = Read(Lexicon);
        var derived = await Derive(glossary).ConfigureAwait(false);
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

        report
            .Scenarios.Should()
            .ContainSingle()
            .Which.Status.Should()
            .Be(ScenarioStatus.Passed);
    }

    [Test]
    public async Task Without_read_by_a_view_shows_a_person_only_their_own()
    {
        var lexicon = Lexicon.Replace("  Read by: staff\n", "", StringComparison.Ordinal);

        var derived = await Derive(Read(lexicon)).ConfigureAwait(false);

        derived
            .Problems.Should()
            .Contain(p =>
                p.Message.Contains("Bo's returns show status nothing", StringComparison.Ordinal)
            );
    }
}
