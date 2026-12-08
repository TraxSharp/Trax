using System.Globalization;
using AwesomeAssertions;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Trax.Effect.Tests.Meta.Tests;

/// <summary>
/// No source under <c>src</c> sets <c>JsonSerializerOptions.DictionaryKeyPolicy</c>. A
/// dictionary's keys are the train's data: a policy that renames them on write (camelCase turned
/// <c>"Ada"</c> into <c>"ada"</c>) is never undone on read, so a queued or stored input comes
/// back with other keys than the caller gave. Member names are a naming policy's business, keys
/// are not.
///
/// <para>
/// A ban file entry cannot say this: a banned symbol bans the property, its reads as well as its
/// writes, and the ban files ship in the Trax.Analyzers package to every consumer.
/// </para>
///
/// <para>Enforces <c>Trax.Docs/adr/0023-caller-supplied-train-input-is-read-case-insensitively.md</c>.</para>
/// </summary>
[TestFixture]
[Property("adr", "Trax.Docs/adr/0023-caller-supplied-train-input-is-read-case-insensitively.md")]
public class NoDictionaryKeyPolicyTests
{
    private const string Adr =
        "Trax.Docs/adr/0023-caller-supplied-train-input-is-read-case-insensitively.md";

    [Test]
    public async Task No_source_sets_a_dictionary_key_policy()
    {
        var offenders = new List<string>();
        foreach (var file in SourceFiles.CSharp("src"))
        {
            var root = await CSharpSyntaxTree
                .ParseText(await File.ReadAllTextAsync(file).ConfigureAwait(false))
                .GetRootAsync()
                .ConfigureAwait(false);
            offenders.AddRange(
                root.DescendantNodes()
                    .OfType<AssignmentExpressionSyntax>()
                    .Where(SetsDictionaryKeyPolicy)
                    .Select(a =>
                        $"{RepoRoot.Relative(file).Replace('\\', '/')}:"
                        + (a.GetLocation().GetLineSpan().StartLinePosition.Line + 1).ToString(
                            CultureInfo.InvariantCulture
                        )
                    )
            );
        }

        offenders
            .Should()
            .BeEmpty(
                "a dictionary's keys are data, and a key policy renames them on write and never "
                    + $"back on read. See {Adr}"
            );
    }

    private static bool SetsDictionaryKeyPolicy(AssignmentExpressionSyntax assignment) =>
        assignment.Left switch
        {
            IdentifierNameSyntax name => IsPolicy(name.Identifier.ValueText),
            MemberAccessExpressionSyntax access => IsPolicy(access.Name.Identifier.ValueText),
            _ => false,
        };

    private static bool IsPolicy(string name) =>
        string.Equals(name, "DictionaryKeyPolicy", StringComparison.Ordinal);
}
