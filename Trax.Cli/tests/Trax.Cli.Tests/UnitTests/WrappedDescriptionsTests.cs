using System.Text;
using AwesomeAssertions;
using Trax.Cli.Generator.Contracts;
using Trax.Cli.Schema.GraphQL;
using Trax.Core.Extensions;

namespace Trax.Cli.Tests.UnitTests;

/// <summary>
/// A <c>"…"</c> description wrapped over lines is read as the text its author meant, without moving anything after
/// it: a parse error below it is reported at the line and column it is on in the file. Trax.Api.GraphQL reads a
/// contract schema with its own copy of the reader, which must stay this one.
/// </summary>
public class WrappedDescriptionsTests
{
    [Test]
    public void A_parse_error_after_a_wrapped_description_names_its_line_in_the_file()
    {
        const string sdl =
            "type Query {\n"
            + "  \"One live session,\\nread on join and\n"
            + "  when the push is refused.\" session: String\n"
            + "}\n"
            + "\n"
            + "type Broken {\n"
            + "  a: String\n"
            + "  b: !\n"
            + "}\n";

        var act = () => ContractSchema.Read("x.graphql", Encoding.UTF8.GetBytes(sdl));

        act.Should().Throw<InvalidOperationException>().WithMessage("*(line 8, column 6).");
    }

    [Test]
    public void A_wrapped_description_keeps_the_lines_and_columns_after_it()
    {
        const string sdl =
            "type Query {\n  \"Ends in a quote \\\" and\\na backslash \\\\\n  here\\\\\" session: String\n}\n";

        var read = WrappedDescriptions.Read(sdl);

        read.Split('\n').Length.Should().Be(sdl.Split('\n').Length);
        read.Split('\n')[2]
            .IndexOf("session", StringComparison.Ordinal)
            .Should()
            .Be(sdl.Split('\n')[2].IndexOf("session", StringComparison.Ordinal));
        GraphQLParser
            .Parser.Parse(read)
            .Definitions.OfType<GraphQLParser.AST.GraphQLObjectTypeDefinition>()
            .Single()
            .Fields.NotNull()
            .Items.Single()
            .Description.NotNull()
            .Value.ToString()
            .Should()
            .Be("Ends in a quote \" and\na backslash \\\n  here\\");
    }

    /// <summary>
    /// Trax.Cli and Trax.Api.GraphQL may not reference each other, so each keeps a copy of the reader. The copies
    /// differ in their namespace line only, so the CLI reads a file as the host that serves it does.
    /// </summary>
    [Test]
    public async Task The_cli_and_host_copies_of_the_reader_are_the_same()
    {
        var root = RepositoryRoot();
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

        static IEnumerable<string> Body(IEnumerable<string> lines) =>
            lines.Where(l => !l.StartsWith("namespace ", StringComparison.Ordinal));

        Body(cli).Should().Equal(Body(host));
        cli.Should().Contain("namespace Trax.Cli.Schema.GraphQL;");
        host.Should().Contain("namespace Trax.Api.GraphQL.Contracts;");
    }

    // The directory above the test binary that holds global.json, Trax.Cli and Trax.Api.
    private static string RepositoryRoot()
    {
        for (
            var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            dir is not null;
            dir = dir.Parent
        )
            if (
                File.Exists(Path.Combine(dir.FullName, "global.json"))
                && Directory.Exists(Path.Combine(dir.FullName, "Trax.Api"))
            )
                return dir.FullName;
        throw new InvalidOperationException("No repository root above the test directory.");
    }
}
