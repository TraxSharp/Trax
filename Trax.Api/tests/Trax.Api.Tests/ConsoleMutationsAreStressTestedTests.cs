using System.Text.RegularExpressions;
using AwesomeAssertions;
using HotChocolate;
using HotChocolate.Language;
using HotChocolate.Types;
using Trax.Api.GraphQL.Validation;
using Trax.Core.Extensions;

namespace Trax.Api.Tests;

/// <summary>
/// Every mutation the operations console sends is measured at scale: the guard reads the console's GraphQL
/// documents, collects each mutation field they call (through <c>operations</c> and its namespaces, and the other
/// roots the console writes to), and fails on any field no file of <c>Trax.Api.Tests.Stress</c> calls. A new console
/// action therefore lands with its stress test, as central ADR 0022 asks: another frontend will call it the way the
/// console does.
/// </summary>
/// <remarks>
/// A stress file measures a field when its GraphQL text names it followed by its arguments or its selection
/// (<c>resumeExecution(</c>, <c>resume {</c>), or when it labels a measurement with the field's path
/// (<c>"operations.cancelExecution"</c>), as a test that calls the resolver directly does. Enforces
/// <c>Trax.Docs/adr/0022-the-dashboard-and-the-api-share-one-operation-per-action.md</c>.
/// </remarks>
[TestFixture]
[Property("adr", Adr)]
public class ConsoleMutationsAreStressTestedTests
{
    private const string Adr =
        "Trax.Docs/adr/0022-the-dashboard-and-the-api-share-one-operation-per-action.md";

    /// <summary>
    /// Console mutations with no stress test, each with the reason. Each entry is temporary: the change that adds the
    /// test removes its line.
    /// </summary>
    private static readonly Dictionary<string, string> NoStressTest = new(StringComparer.Ordinal);

    [Test]
    public async Task Every_console_mutation_is_called_by_a_stress_test()
    {
        var mutations = ConsoleMutations(
            await OperationsIsAdminOnlyTests.FullSchemaAsync().ConfigureAwait(false)
        );
        var stress = StressSources();

        string.Join(
                ", ",
                mutations
                    .Where(m => !NoStressTest.ContainsKey(m.Path) && !Measured(stress, m))
                    .Select(m => m.Path)
                    .Order(StringComparer.Ordinal)
            )
            .Should()
            .BeEmpty(
                "every mutation the console sends is measured at millions of rows in Trax.Api.Tests.Stress, per "
                    + Adr
            );
    }

    [Test]
    public async Task Every_listed_exception_is_still_a_console_mutation_without_a_stress_test()
    {
        var mutations = ConsoleMutations(
            await OperationsIsAdminOnlyTests.FullSchemaAsync().ConfigureAwait(false)
        );
        var stress = StressSources();

        string.Join(
                ", ",
                NoStressTest.Keys.Where(path =>
                    !mutations.Exists(m =>
                        string.Equals(m.Path, path, StringComparison.Ordinal)
                        && !Measured(stress, m)
                    )
                )
            )
            .Should()
            .BeEmpty("an exception is removed once its mutation has a stress test, per " + Adr);
    }

    [Test]
    public async Task The_guard_reads_the_consoles_mutations()
    {
        var mutations = ConsoleMutations(
            await OperationsIsAdminOnlyTests.FullSchemaAsync().ConfigureAwait(false)
        );

        mutations
            .Select(m => m.Path)
            .Should()
            .Contain(
                [
                    "operations.cancelExecution",
                    "operations.deadLetters.acknowledgeDeadLetter",
                    "operations.config.resume",
                    "persistedOperations.uploadPersistedOperation",
                ],
                "the guard would pass vacuously on an empty read"
            );
    }

    [Test]
    public void A_field_counts_as_measured_when_a_stress_file_calls_it_or_labels_a_measurement_with_it()
    {
        string[] stress =
        [
            "Mutate(\"resume { success }\", ct, \"config\")",
            "MeasureAsync(\"operations.cancelExecution\", ListBudget, ...)",
        ];

        Measured(stress, ("operations.config.resume", "resume")).Should().BeTrue();
        Measured(stress, ("operations.cancelExecution", "cancelExecution")).Should().BeTrue();
        Measured(stress, ("operations.resumeExecution", "resumeExecution")).Should().BeFalse();
        Measured(stress, ("operations.cancel", "cancel")).Should().BeFalse();
        Measured(
                ["// resumeExecution is not measured here"],
                ("operations.resumeExecution", "resumeExecution")
            )
            .Should()
            .BeFalse();
    }

    // A stress file measures a field when its GraphQL text calls it, or when a measurement is labelled with its path,
    // as MeasureAsync's first argument is for a test that calls the resolver directly.
    private static bool Measured(IEnumerable<string> sources, (string Path, string Field) mutation)
    {
        var label = new Regex(
            "\"" + Regex.Escape(mutation.Path) + @"(?![\w.])",
            RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1)
        );
        return Called(sources, mutation.Field) || sources.Any(s => label.IsMatch(s));
    }

    private static bool Called(IEnumerable<string> sources, string field)
    {
        var call = new Regex(
            $@"\b{Regex.Escape(field)}\s*[({{]",
            RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1)
        );
        return sources.Any(s => call.IsMatch(s));
    }

    // Each mutation field the console's documents call, as its path from the root (operations.config.resume) and its
    // name. A root field with no arguments, and a field marked as a namespace, groups others and is walked into.
    private static List<(string Path, string Field)> ConsoleMutations(ISchemaDefinition schema)
    {
        var mutation = schema.MutationType.NotNull();
        var found = new List<(string Path, string Field)>();
        var unread = new List<string>();
        foreach (var text in OperationsIsAdminOnlyTests.DashboardDocuments())
        foreach (
            var operation in Utf8GraphQLParser
                .Parse(text)
                .Definitions.OfType<OperationDefinitionNode>()
                .Where(o => o.Operation == OperationType.Mutation)
        )
            Walk(mutation, operation.SelectionSet, "", root: true, found, unread);

        unread.Should().BeEmpty("a selection the guard cannot read would hide a mutation from it");
        return found.DistinctBy(m => m.Path, StringComparer.Ordinal).ToList();
    }

    private static void Walk(
        IObjectTypeDefinition type,
        SelectionSetNode selections,
        string path,
        bool root,
        List<(string Path, string Field)> found,
        List<string> unread
    )
    {
        foreach (var selection in selections.Selections)
        {
            if (selection is not FieldNode node)
            {
                unread.Add($"{path} {selection.Kind}");
                continue;
            }
            var name = node.Name.Value;
            var here = path.Length == 0 ? name : $"{path}.{name}";
            if (!type.Fields.TryGetField(name, out var field))
            {
                unread.Add(here);
                continue;
            }
            var groups = (root && field.Arguments.Count == 0) || NamespaceField.IsNamespace(field);
            if (
                groups
                && field.Type.NamedType() is IObjectTypeDefinition inner
                && node.SelectionSet is { } under
            )
                Walk(inner, under, here, root: false, found, unread);
            else
                found.Add((here, name));
        }
    }

    private static List<string> StressSources()
    {
        var folder = System.IO.Path.Combine(
            OperationsIsAdminOnlyTests.RepoFolder("Trax.Api"),
            "tests",
            "Trax.Api.Tests.Stress"
        );
        var sources = Directory
            .EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
            .Where(f =>
                !f.Contains(
                    $"{System.IO.Path.DirectorySeparatorChar}obj{System.IO.Path.DirectorySeparatorChar}",
                    StringComparison.Ordinal
                )
            )
            .Select(File.ReadAllText)
            .ToList();
        sources.Should().NotBeEmpty($"the stress suite's sources are read from {folder}");
        return sources;
    }
}
