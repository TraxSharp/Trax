using AwesomeAssertions;
using HotChocolate.Language;
using Trax.Api.GraphQL.Contracts;

namespace Trax.Api.Tests.Contracts;

/// <summary>
/// A <c>"…"</c> description wrapped over several lines, which the GraphQL spec forbids and some
/// owners write anyway, is read as the block string its author meant. A document the spec allows
/// is read unchanged: it never has a line break inside a <c>"…"</c> string.
/// </summary>
[TestFixture]
public class WrappedDescriptionsTests
{
    [TestCase("type Query { \"One line.\" a: String }")]
    [TestCase("type Query {\n  \"\"\"\n  A block\n  string.\n  \"\"\"\n  a: String\n}")]
    [TestCase("# a comment with a \" quote\ntype Query { a: String }")]
    [TestCase("type Query { \"An \\\"escaped\\\" quote\\nand an escaped line break.\" a: String }")]
    [TestCase("type Query { a(b: String = \"x\"): String }")]
    [TestCase("\"\"\"A block with \\\"\"\" inside\"\"\" type Query { a: String }")]
    public void A_document_the_spec_allows_is_read_unchanged(string sdl) =>
        WrappedDescriptions.Read(sdl).Should().Be(sdl);

    [Test]
    public void A_description_wrapped_over_lines_reads_as_its_lines()
    {
        const string sdl = """
            type Query {
              "One live session, read on join and
              when the push is refused."
              session: String
            }
            """;

        DescriptionOf(WrappedDescriptions.Read(sdl))
            .Should()
            .Be("One live session, read on join and\nwhen the push is refused.");
    }

    [Test]
    public void Escapes_in_a_wrapped_description_read_as_they_would_on_one_line()
    {
        const string sdl =
            "type Query {\n  \"Says \\\"hi\\\" and\n  \\u0041 letter.\"\n  a: String\n}";

        DescriptionOf(WrappedDescriptions.Read(sdl)).Should().Be("Says \"hi\" and\nA letter.");
    }

    [Test]
    public void Three_quotes_and_a_closing_quote_inside_a_wrapped_description_are_kept()
    {
        const string sdl =
            "type Query {\n  \"Ends in \\\"\\\"\\\" and\n  a quote \\\"\"\n  a: String\n}";

        DescriptionOf(WrappedDescriptions.Read(sdl)).Should().Be("Ends in \"\"\" and\na quote \"");
    }

    [Test]
    public void A_wrapped_description_on_a_type_reads_as_its_lines()
    {
        const string sdl =
            "\"The protocol's machine: LISTED, JOINED, LEFT. The server's own\nstates stay its own.\"\nenum Participation { LISTED JOINED LEFT }\ntype Query { a: Participation }";

        var parsed = Utf8GraphQLParser.Parse(WrappedDescriptions.Read(sdl));

        parsed
            .Definitions.OfType<EnumTypeDefinitionNode>()
            .Single()
            .Description?.Value.Should()
            .Be(
                "The protocol's machine: LISTED, JOINED, LEFT. The server's own\nstates stay its own."
            );
    }

    private static string? DescriptionOf(string sdl) =>
        Utf8GraphQLParser
            .Parse(sdl)
            .Definitions.OfType<ObjectTypeDefinitionNode>()
            .Single()
            .Fields.Single()
            .Description?.Value;

    /// <summary>
    /// Trax.Api.GraphQL and Trax.Cli may not reference each other, so each keeps a copy of the
    /// reader, differing in their namespace line only. Trax.Cli's tests hold the same rule, but CI
    /// runs them only when Trax.Cli or a folder upstream of it changes, which Trax.Api is not.
    /// </summary>
    [Test]
    public async Task The_host_and_cli_copies_of_the_reader_are_the_same()
    {
        var root = RepositoryRoot();
        var host = await File.ReadAllLinesAsync(
                Path.Combine(
                    root,
                    "Trax.Api",
                    "src",
                    "Trax.Api.GraphQL",
                    "Contracts",
                    "WrappedDescriptions.cs"
                )
            )
            .ConfigureAwait(false);
        var cli = await File.ReadAllLinesAsync(
                Path.Combine(
                    root,
                    "Trax.Cli",
                    "src",
                    "Trax.Cli",
                    "Schema",
                    "GraphQL",
                    "WrappedDescriptions.cs"
                )
            )
            .ConfigureAwait(false);

        static IEnumerable<string> Body(IEnumerable<string> lines) =>
            lines.Where(l => !l.StartsWith("namespace ", StringComparison.Ordinal));

        Body(host).Should().Equal(Body(cli));
        host.Should().Contain("namespace Trax.Api.GraphQL.Contracts;");
        cli.Should().Contain("namespace Trax.Cli.Schema.GraphQL;");
    }

    // The directory above the test binary that holds global.json, Trax.Api and Trax.Cli.
    private static string RepositoryRoot()
    {
        for (
            var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            dir is not null;
            dir = dir.Parent
        )
            if (
                File.Exists(Path.Combine(dir.FullName, "global.json"))
                && Directory.Exists(Path.Combine(dir.FullName, "Trax.Cli"))
            )
                return dir.FullName;
        throw new InvalidOperationException("No repository root above the test directory.");
    }
}
