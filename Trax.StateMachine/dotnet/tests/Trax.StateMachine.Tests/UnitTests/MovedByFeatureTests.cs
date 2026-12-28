using System.Text.Json.Nodes;
using AwesomeAssertions;
using Trax.Core.Extensions;
using Trax.StateMachine.Features;
using Trax.StateMachine.Gherkin;

namespace Trax.StateMachine.Tests.UnitTests;

/// <summary>
/// <c>Moved by:</c> under a trigger names the actors whose people fire it on every owner's instances. A scenario may
/// then say a staff member accepts a customer's return; derivation writes the trigger's roles as the host file's
/// <c>movedBy</c> and a line of the access report, and the run moves the customer's instance. Without the line a person
/// acting on another's instance is a problem, as before.
/// </summary>
public class MovedByFeatureTests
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

          State: Draft    "is a draft"
          State: Accepted "is accepted"

          Trigger: Accept "accepts {subject}"
            Moved by: staff
        """;

    private const string Feature = """
        Feature: Returns
          Background:
            Given Ada is a customer
            And Bo is a staff member
            And Ada has a return

          Scenario: Staff accept a customer's return
            When Bo accepts Ada's return
            Then Ada's return is accepted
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
    public async Task The_movers_roles_are_the_host_files_movedBy_and_a_line_of_the_report()
    {
        var derived = await Derive(Read(Lexicon)).ConfigureAwait(false);

        derived.Problems.Should().BeEmpty();
        var machine = JsonNode
            .Parse(derived.Host.NotNull())
            .NotNull()["machines"]
            .NotNull()["return"]
            .NotNull();
        machine["movedBy"]
            .NotNull()
            .ToJsonString()
            .Should()
            .Be("""{"Accept":{"roles":[["staff"]]}}""");
        machine["triggers"]
            .NotNull()["Accept"]
            .NotNull()
            .ToJsonString()
            .Should()
            .Be("""{"roles":[["staff"]]}""");
        derived.Access.NotNull().Should().Contain("return Accept moved by: staff\n");
    }

    [Test]
    public async Task A_staff_member_moves_a_customers_instance_in_a_run_in_memory()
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

        report.Scenarios.Should().ContainSingle().Which.Status.Should().Be(ScenarioStatus.Passed);
    }

    [Test]
    public async Task Without_moved_by_acting_on_anothers_instance_is_a_problem()
    {
        var lexicon = Lexicon.Replace("\n    Moved by: staff", "", StringComparison.Ordinal);

        var derived = await Derive(Read(lexicon)).ConfigureAwait(false);

        derived
            .Problems.Should()
            .Contain(p => p.Message.Contains("acts on Ada's", StringComparison.Ordinal));
    }

    // A trigger staff are not granted: a reader acting on another's instance with it is shown refused.
    private static readonly string WithWithdraw =
        Lexicon.Replace(
            "  State: Accepted \"is accepted\"",
            "  State: Accepted \"is accepted\"\n  State: Withdrawn \"is withdrawn\"",
            StringComparison.Ordinal
        ) + "\n  Trigger: Withdraw \"withdraws {subject}\"";

    private static string Refused(string then) =>
        Feature
        + $"""


              Scenario: Ada withdraws her return
                When Ada withdraws her return
                Then Ada's return is withdrawn

              Scenario: Staff may not withdraw a customer's return
                When Bo withdraws Ada's return
                {then}
            """;

    [Test]
    public async Task A_reader_shown_refused_a_trigger_they_are_not_granted_derives_and_runs()
    {
        var glossary = Read(WithWithdraw);
        var feature = Refused("Then Bo is not allowed\n    And Ada's return is still a draft");
        var derived = await FeatureDerivation
            .DeriveAsync(glossary, [("returns.feature", feature)])
            .ConfigureAwait(false);
        derived.Problems.Should().BeEmpty();
        derived.Access.NotNull().Should().Contain("return Withdraw: customer\n");

        var report = await FeatureRun
            .RunAsync(
                glossary,
                [("returns.feature", feature)],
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

        report.Scenarios.Should().OnlyContain(s => s.Status == ScenarioStatus.Passed);
    }

    [Test]
    public async Task A_reader_acting_without_the_grant_who_is_not_shown_refused_is_a_problem()
    {
        var derived = await FeatureDerivation
            .DeriveAsync(
                Read(WithWithdraw),
                [("returns.feature", Refused("Then Ada's return is withdrawn"))]
            )
            .ConfigureAwait(false);

        derived
            .Problems.Should()
            .Contain(p =>
                p.Message.Contains("say the person is not allowed", StringComparison.Ordinal)
            );
    }

    [Test]
    public void A_mover_who_is_not_a_reader_is_refused()
    {
        var lexicon = Lexicon.Replace("  Read by: staff\n", "", StringComparison.Ordinal);

        var reading = Gherkin.Lexicon.Read("returns.lexicon", lexicon);

        reading
            .Problems.Should()
            .Contain(p =>
                p.Message.Contains("is not under the machine's 'readBy'", StringComparison.Ordinal)
            );
    }
}
