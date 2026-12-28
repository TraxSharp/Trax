using AwesomeAssertions;
using Trax.Core.Extensions;
using Trax.StateMachine.Gherkin;
using Trax.StateMachine.Testing;

namespace Trax.StateMachine.Tests.UnitTests;

/// <summary>
/// The shipped check that the machines an app commits are what its features derive: current files pass, and a feature
/// changed without regenerating, a file deleted, or a machine no feature derives any more fails, naming the file.
/// </summary>
public class CommittedMachinesTests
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
        """;

    private const string Feature = """
        Feature: Returns
          Scenario: Sending a return
            Given Ada is a customer
            And Ada has a return
            When Ada sends her return
            Then Ada's return is sent
        """;

    private string _root = "";

    private string Features => Path.Combine(_root, "features");

    private string Machines => Path.Combine(_root, "machines");

    [SetUp]
    public async Task WriteTheFeaturesAndTheirMachines()
    {
        _root = Directory.CreateTempSubdirectory("trax-committed-machines-").FullName;
        Directory.CreateDirectory(Features);
        Directory.CreateDirectory(Machines);
        await File.WriteAllTextAsync(Path.Combine(Features, "returns.lexicon"), Lexicon);
        await File.WriteAllTextAsync(Path.Combine(Features, "returns.feature"), Feature);

        // As trax machine from-gherkin writes them.
        var lexicon = Gherkin.Lexicon.ReadDirectory(Features).NotNull();
        var derived = FeatureMachines.Derive(
            lexicon.GlossaryOrThrow(),
            [new FeatureFile("returns.feature", Feature)]
        );
        derived.Succeeded.Should().BeTrue(string.Join('\n', derived.Problems));
        foreach (var (id, ir) in derived.Irs)
            await File.WriteAllTextAsync(Path.Combine(Machines, id + ".ir.json"), ir + "\n");
        await File.WriteAllTextAsync(Path.Combine(Machines, "host.json"), derived.Host + "\n");
        await File.WriteAllTextAsync(Path.Combine(Machines, "access.txt"), derived.Access);
        await File.WriteAllTextAsync(Path.Combine(Machines, "glossary.json"), lexicon.Json);
    }

    [TearDown]
    public void DeleteThem() => Directory.Delete(_root, recursive: true);

    [Test]
    public async Task Current_files_pass()
    {
        (await CommittedMachines.CheckAsync(Features, Machines)).Should().BeEmpty();
        await CommittedMachines.AssertCurrentAsync(Features, Machines);
    }

    [Test]
    public async Task A_feature_changed_without_regenerating_fails_naming_the_file()
    {
        // The state is renamed: the IR changes, the feature reads the same.
        await File.WriteAllTextAsync(
            Path.Combine(Features, "returns.lexicon"),
            Lexicon.Replace("State: Sent ", "State: Posted", StringComparison.Ordinal)
        );

        await FluentActions
            .Awaiting(() => CommittedMachines.AssertCurrentAsync(Features, Machines))
            .Should()
            .ThrowAsync<InvalidOperationException>()
            .WithMessage("*return.ir.json is stale*");
    }

    [Test]
    public async Task A_missing_file_and_a_machine_no_longer_derived_are_named()
    {
        File.Delete(Path.Combine(Machines, "access.txt"));
        await File.WriteAllTextAsync(Path.Combine(Machines, "old.ir.json"), "{}\n");

        var problems = await CommittedMachines.CheckAsync(Features, Machines);

        problems.Should().HaveCount(2);
        problems
            .Should()
            .Contain(p => p.Contains("access.txt is missing", StringComparison.Ordinal));
        problems
            .Should()
            .Contain(p => p.Contains("old.ir.json no longer derives", StringComparison.Ordinal));
    }

    [Test]
    public async Task Features_that_do_not_derive_are_reported_rather_than_compared()
    {
        await File.AppendAllTextAsync(
            Path.Combine(Features, "returns.feature"),
            "\n    When Ada shreds her return\n"
        );

        var problems = await CommittedMachines.CheckAsync(Features, Machines);

        problems.Should().NotBeEmpty();
        problems
            .Should()
            .OnlyContain(p => p.StartsWith("the features do not derive", StringComparison.Ordinal));
    }
}
