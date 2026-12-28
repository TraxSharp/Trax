using System.Text.Json.Nodes;
using AwesomeAssertions;
using Trax.Core.Extensions;
using Trax.StateMachine.Features;
using Trax.StateMachine.Tests.Helpers;

namespace Trax.StateMachine.Tests.Conformance;

/// <summary>
/// A machine id is kebab-case wherever it is read: the builder, the feature names and the TypeScript generators take
/// and refuse the same ids, the ones <c>conformance/machine-ids.json</c> lists, which the TypeScript tests read too.
/// </summary>
public class MachineIdParityTests
{
    private enum S
    {
        Open,
    }

    private enum T
    {
        Go,
    }

    private static readonly JsonNode IdsFile = JsonNode
        .Parse(File.ReadAllText(Path.Combine(FixturePaths.ConformanceRoot, "machine-ids.json")))
        .NotNull();

    private static IEnumerable<string> Ids(string side) =>
        IdsFile[side].NotNull().AsArray().Select(id => id.NotNull().GetValue<string>());

    public static IEnumerable<string> Accepted() => Ids("accepted");

    public static IEnumerable<string> Refused() => Ids("refused");

    [TestCaseSource(nameof(Accepted))]
    public void The_builder_and_the_feature_names_take_an_accepted_id(string id)
    {
        var take = () => new MachineBuilder<S, T>().Id(id);

        take.Should().NotThrow();
        Names.MachineId.IsMatch(id).Should().BeTrue();
    }

    [TestCaseSource(nameof(Refused))]
    public void The_builder_and_the_feature_names_refuse_a_refused_id(string id)
    {
        var take = () => new MachineBuilder<S, T>().Id(id);

        take.Should().Throw<ArgumentException>().WithMessage("*kebab-case*");
        Names.MachineId.IsMatch(id).Should().BeFalse();
    }
}
