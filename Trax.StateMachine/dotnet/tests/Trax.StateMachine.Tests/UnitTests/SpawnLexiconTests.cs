using System.Text.Json.Nodes;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Trax.Core.Extensions;
using Trax.StateMachine.Features;
using Trax.StateMachine.Gherkin;
using Trax.StateMachine.Persistence;
using Trax.StateMachine.Persistence.FromIr;
using Trax.StateMachine.Tests.Fakes;

namespace Trax.StateMachine.Tests.UnitTests;

/// <summary>
/// A machine that spawns another, written as a lexicon: <c>Spawns: parcel in Shipping</c> with its outcomes, and the
/// parcel's <c>State: ... ends</c> and <c>fails</c>. It derives the same IR as the C# machines in
/// <see cref="ShipmentMachines"/>, and a host file that names the child and where it ends.
/// </summary>
public class SpawnLexiconTests
{
    private const string Lexicon = """
        Version: 1

        Actor: customer "a customer"
          Any signed-in

        Machine: order
          Owned by: customer
          Started by: "has an order"
          Context: parcelId is a uuid, may be empty

          State: Placed    "is placed"
          State: Shipping  "is shipping"
          State: Delivered "is delivered"
          State: Missing   "is missing"

          Trigger: Ship "ships {subject}"
            Keeps

          Spawns: parcel in Shipping
            Outcome: "the parcel arrives"       when it is done
            Outcome: "the parcel is lost"       when it fails
            Outcome: "the parcel is called off" when it is called off

        Machine: parcel
          Owned by: customer
          Started by: "has a parcel"

          State: Packed  "is packed"
          State: Arrived "has arrived" ends
          State: Lost    "is lost" fails

          Trigger: Send "sends {subject}"
            Keeps
        """;

    private static string Scenario(string name, string outcome, string then) =>
        $"""

              Scenario: {name}
                When Ada ships her order
                Then Ada's order is shipping
                When {outcome}
                Then Ada's order {then}
            """;

    private const string Background = """
        Feature: Shipping
          Background:
            Given Ada is a customer
            And Ada has an order
        """;

    private static readonly string Feature =
        Background
        + Scenario("The parcel arrives", "the parcel arrives", "is delivered")
        + Scenario("The parcel is lost", "the parcel is lost", "is missing")
        + Scenario("The parcel is called off", "the parcel is called off", "is missing")
        + """


              Scenario: A parcel is sent
                Given Ada has a parcel
                When Ada sends her parcel
                Then Ada's parcel has arrived
            """
        + "\n";

    private static DerivedMachines Derive(string lexicon)
    {
        var reading = Gherkin.Lexicon.Read("shipping.lexicon", lexicon);
        reading.Problems.Should().BeEmpty();
        return FeatureMachines.Derive(
            reading.Glossary.NotNull(),
            [new FeatureFile("shipping.feature", Feature)]
        );
    }

    [Test]
    public void A_spawning_machine_written_as_a_lexicon_derives_the_ir_of_the_csharp_one()
    {
        var derived = Derive(Lexicon);

        derived.Succeeded.Should().BeTrue(string.Join('\n', derived.Problems));
        Same(derived.Irs["order"], IrExporter.Export(ShipmentMachines.Order()));
        Same(derived.Irs["parcel"], IrExporter.Export(ShipmentMachines.ParcelMachine()));
    }

    [Test]
    public void The_host_file_names_the_child_its_id_field_and_where_it_ends()
    {
        var host = JsonNode.Parse(Derive(Lexicon).Host.NotNull()).NotNull();

        host["machines"]
            .NotNull()["order"]
            .NotNull()["invokes"]
            .NotNull()["Shipping"]
            .NotNull()
            .ToJsonString()
            .Should()
            .Be("""{"childId":"parcelId","spawns":"parcel"}""");
        host["machines"]
            .NotNull()["parcel"]
            .NotNull()["ends"]
            .NotNull()
            .ToJsonString()
            .Should()
            .Be("""{"Arrived":"done","Lost":"failed"}""");
    }

    [Test]
    public void A_host_replays_the_spawn_and_the_ends_and_finds_the_child_by_its_id()
    {
        var derived = Derive(Lexicon);
        var host = HostFile.Read(derived.Host.NotNull());
        var machines = IrMachines.Create(
            derived
                .Irs.Select(kv => new IrMachines.Source(
                    JsonNode.Parse(kv.Value).NotNull().AsObject(),
                    host.Machines[kv.Key]
                ))
                .ToList(),
            []
        );
        var order = (IMachineInternals)
            machines.Single(m => string.Equals(m.Name, "order", StringComparison.Ordinal));
        var parcel = (IMachineInternals)
            machines.Single(m => string.Equals(m.Name, "parcel", StringComparison.Ordinal));

        order.Spawns.Should().ContainSingle().Which.Child.ChildName.Should().Be("parcel");
        parcel
            .Ends.Should()
            .BeEquivalentTo(
                new Dictionary<string, InvokeOutcomeKind>(StringComparer.Ordinal)
                {
                    ["Arrived"] = InvokeOutcomeKind.Done,
                    ["Lost"] = InvokeOutcomeKind.Failed,
                }
            );
        using var services = new ServiceCollection().BuildServiceProvider();
        // The only problem left is the provider's: these services register no database.
        SpawnsStartupValidator
            .Problems((IMachine)order, machines.ToList(), services)
            .Should()
            .ContainSingle()
            .Which.Should()
            .Contain("InMemory");
    }

    [Test]
    public void A_child_read_by_someone_its_parent_is_not_is_refused()
    {
        var widened = Lexicon
            .Replace(
                "Actor: customer \"a customer\"\n  Any signed-in",
                "Actor: customer \"a customer\"\n  Any signed-in\nActor: staff \"a staff member\"\n  Roles: staff",
                StringComparison.Ordinal
            )
            .Replace(
                "Started by: \"has a parcel\"",
                "Started by: \"has a parcel\"\n  Read by: staff",
                StringComparison.Ordinal
            );

        var reading = Gherkin.Lexicon.Read("shipping.lexicon", widened);

        reading.Problems.Should().ContainSingle().Which.Message.Should().Contain("may not widen");
    }

    // The two IRs, compared as JSON so a difference names the key it is at.
    private static void Same(string lexicon, string csharp) =>
        JsonNode
            .DeepEquals(JsonNode.Parse(lexicon), JsonNode.Parse(csharp))
            .Should()
            .BeTrue($"the lexicon's IR\n{lexicon}\nis the C# one's\n{csharp}");
}
