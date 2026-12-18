using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Trax.Core.Extensions;
using Trax.StateMachine.Features;
using Trax.StateMachine.Gherkin;
using Trax.StateMachine.Gherkin.Lexical;
using Trax.StateMachine.Tests.Helpers;

namespace Trax.StateMachine.Tests.UnitTests;

/// <summary>
/// The lexicon is what people write, and the glossary what Trax derives from it (ADR <c>Trax.Docs/adr/0059</c>; the grammar is
/// <c>conformance/lexicon.md</c>). The corpus under <c>conformance/formats/lexicon/</c> holds the reader to it: each
/// valid lexicon elaborates to its glossary byte for byte, every valid glossary has a lexicon, and each invalid one is
/// refused at the line its first comment names.
/// </summary>
public partial class LexiconTests
{
    private static string Formats => Path.Combine(FixturePaths.ConformanceRoot, "formats");

    private static string Valid => Path.Combine(Formats, "lexicon", "valid");

    private static string Invalid => Path.Combine(Formats, "lexicon", "invalid");

    private static string GlossaryOf(string lexicon)
    {
        var name = Path.GetFileNameWithoutExtension(lexicon);
        var own = Path.Combine(Valid, name + ".json");
        return File.Exists(own) ? own : Path.Combine(Formats, "glossary", "valid", name + ".json");
    }

    public static IEnumerable<string> ValidLexicons() =>
        Directory
            .GetFiles(Valid, "*.lexicon")
            .Order(StringComparer.Ordinal)
            .Select(f => Path.GetFileName(f));

    public static IEnumerable<string> InvalidLexicons() =>
        Directory
            .GetFiles(Invalid, "*.lexicon")
            .Order(StringComparer.Ordinal)
            .Select(f => Path.GetFileName(f))
            .Concat(Directory.GetDirectories(Invalid).Select(d => Path.GetFileName(d)));

    public static IEnumerable<string> ValidGlossaries() =>
        Directory
            .GetFiles(Path.Combine(Formats, "glossary", "valid"), "*.json")
            .Order(StringComparer.Ordinal)
            .Select(f => Path.GetFileName(f));

    [TestCaseSource(nameof(ValidLexicons))]
    public void A_valid_lexicon_elaborates_to_its_glossary_byte_for_byte(string name)
    {
        var path = Path.Combine(Valid, name);
        var expected = File.ReadAllText(GlossaryOf(path));

        var reading = Lexicon.Read(path, File.ReadAllText(path));

        reading.Problems.Should().BeEmpty();
        reading.Json.Should().Be(expected);
        // Backed by meaning, not only bytes: the two read to the same document.
        JsonNode
            .DeepEquals(JsonNode.Parse(reading.Json.NotNull()), JsonNode.Parse(expected))
            .Should()
            .BeTrue();
        Glossary
            .Read(expected)
            .Machines.Keys.Should()
            .Equal(reading.Glossary.NotNull().Inner.Machines.Keys);
    }

    [TestCaseSource(nameof(ValidGlossaries))]
    public void Every_valid_glossary_has_a_lexicon(string name)
    {
        File.Exists(Path.Combine(Valid, Path.ChangeExtension(name, Lexicon.Extension)))
            .Should()
            .BeTrue($"formats/glossary/valid/{name} is a glossary a lexicon must be able to say");
    }

    [TestCaseSource(nameof(ValidGlossaries))]
    public void Every_valid_glossary_is_written_in_the_canonical_form(string name)
    {
        var text = File.ReadAllText(Path.Combine(Formats, "glossary", "valid", name));

        GlossaryWriter.Write(JsonNode.Parse(text).NotNull().AsObject()).Should().Be(text);
    }

    [TestCaseSource(nameof(InvalidLexicons))]
    public void An_invalid_lexicon_is_refused_at_its_line(string name)
    {
        var path = Path.Combine(Invalid, name);
        var directory = Directory.Exists(path);
        var first = directory
            ? Directory.GetFiles(path, "*.lexicon").Order(StringComparer.Ordinal).First()
            : path;
        var expect = Expect.Match(File.ReadLines(first).First());
        expect
            .Success.Should()
            .BeTrue($"{name} starts with '# expect <line>: <words of the problem>'");
        var line = long.Parse(
            expect.Groups["line"].Value,
            System.Globalization.CultureInfo.InvariantCulture
        );
        var words = expect.Groups["words"].Value.Trim();

        var reading = directory
            ? Lexicon.ReadDirectory(path).NotNull()
            : Lexicon.Read(path, File.ReadAllText(path));

        reading.Succeeded.Should().BeFalse();
        reading.Json.Should().BeNull();
        reading.Problems.Should().NotBeEmpty();
        var problem = reading.Problems[0];
        problem.Message.Should().Contain(words, $"the problem was {problem}");
        problem.Line.Should().Be(line, $"the problem was {problem}");
        // Only the case about a glossary.json beside the lexicon names one.
        if (!words.Contains("glossary.json", StringComparison.Ordinal))
            problem.Message.Should().NotContain("glossary.json");
        problem.Message.Should().NotContain("/machines/");
    }

    [Test]
    public void A_problem_derivation_finds_with_the_glossary_is_reported_at_its_lexicon_line()
    {
        const string lexicon = """
            Version: 1
            Actor: member "a member"
              Any signed-in
            Machine: note
              Owned by: member
              Started by: "has a note"
              Differential
              State: Open "is open"
            """;
        const string feature = """
            Feature: Notes
              Scenario: A member has a note
                Given Ada is a member
                And Ada has a note
                Then Ada's note is open
            """;

        var reading = Lexicon.Read("notes.lexicon", lexicon);
        reading.Problems.Should().BeEmpty();
        var derived = FeatureMachines.Derive(
            reading.Glossary.NotNull(),
            [new FeatureFile("notes.feature", feature)]
        );

        derived.Problems.Should().ContainSingle();
        derived.Problems[0].File.Should().Be("notes.lexicon");
        derived.Problems[0].Line.Should().Be(7);
        derived.Problems[0].Message.Should().Contain("asks for a differential block");
    }

    [Test]
    public void A_lexicon_elaborates_the_same_with_any_indentation_and_tabs_between_columns()
    {
        var path = Path.Combine(Valid, "battleship.lexicon");
        var text = File.ReadAllText(path);
        var flat = string.Join(
            '\n',
            text.Split('\n').Select(l => l.TrimStart()).Select(l => Columns.Replace(l, "\t"))
        );

        Lexicon.Read(path, flat).Json.Should().Be(Lexicon.Read(path, text).Json).And.NotBeNull();
    }

    // A run of spaces outside quotes; the fixtures hold no quote with two spaces in it.
    [GeneratedRegex(
        @"  +(?=(?:[^""]*""[^""]*"")*[^""]*\z)",
        RegexOptions.None,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex Columns { get; }

    [Test]
    public void Guards_on_one_line_elaborate_as_a_guard_and_its_also_guarded_by_lines()
    {
        var path = Path.Combine(Valid, "guards-on-one-line.lexicon");
        var text = File.ReadAllText(path);
        var twoLines = text.Replace(
            "Guarded by: hasReason, shortReason",
            "Guarded by: hasReason\n    Also guarded by: shortReason",
            StringComparison.Ordinal
        );

        twoLines.Should().NotBe(text);
        Lexicon
            .Read(path, twoLines)
            .Json.Should()
            .Be(Lexicon.Read(path, text).Json)
            .And.NotBeNull();
    }

    [Test]
    public void Guards_named_on_one_line_come_before_an_also_guarded_by_line()
    {
        const string lexicon = """
            Version: 1
            Actor: customer "a customer"
              Any signed-in
            Machine: return
              Owned by: customer
              State: Draft "is a draft"
              Trigger: Send "sends {subject} with {a} {b} {c}"
                Input: a is a string
                Input: b is a string
                Input: c is a string
                Keeps
                Also guarded by: third
                Guarded by: first, second
              Guard: first when input a is not empty
              Guard: second when input b is not empty
              Guard: third when input c is not empty
            """;

        var reading = Lexicon.Read("order.lexicon", lexicon);

        reading.Problems.Should().BeEmpty();
        var trigger = JsonNode
            .Parse(reading.Json.NotNull())
            .NotNull()["machines"]
            .NotNull()["return"]
            .NotNull()["triggers"]
            .NotNull()["Send"]
            .NotNull();
        trigger["guard"].NotNull().GetValue<string>().Should().Be("first");
        trigger["checks"]
            .NotNull()
            .AsArray()
            .Select(c => c.NotNull().GetValue<string>())
            .Should()
            .Equal("second", "third");
    }

    [Test]
    public void A_lone_surrogate_in_quotes_is_a_problem_at_its_line()
    {
        var reading = Lexicon.Read(
            "bad.lexicon",
            "Version: 1\nActor: member \"a \ud800 member\"\n"
        );

        reading.Succeeded.Should().BeFalse();
        reading.Problems[0].Line.Should().Be(2);
        reading.Problems[0].Message.Should().Contain("not text");
    }

    [Test]
    public void A_keyword_written_against_its_value_reads_as_with_a_space()
    {
        var path = Path.Combine(Valid, "minimal.lexicon");
        var text = File.ReadAllText(path);

        Lexicon
            .Read(
                path,
                text.Replace("Version: 1", "Version:1", StringComparison.Ordinal)
                    .Replace("State: Open", "State:Open", StringComparison.Ordinal)
            )
            .Json.Should()
            .Be(Lexicon.Read(path, text).Json)
            .And.NotBeNull();
    }

    [TestCaseSource(nameof(ValidLexicons))]
    public void A_valid_lexicon_is_in_the_layout_trax_lexicon_format_writes(string name)
    {
        var text = File.ReadAllText(Path.Combine(Valid, name));

        LexiconFormatter.Format(text).Text.Should().Be(text);
    }

    [Test]
    [Category(Categories.CrossEngine)]
    public async Task Every_elaborated_glossary_is_one_the_schema_accepts()
    {
        var names = ValidLexicons().ToList();
        var texts = new List<string>();
        foreach (var n in names)
            texts.Add(
                await File.ReadAllTextAsync(GlossaryOf(Path.Combine(Valid, n)))
                    .ConfigureAwait(false)
            );

        var verdicts = await TwinEngine
            .ValidateFormatAsync("glossary", texts)
            .ConfigureAwait(false);

        names
            .Zip(verdicts)
            .Where(p => p.Second.Count > 0)
            .Select(p => $"{p.First}: {string.Join("; ", p.Second.Take(2))}")
            .Should()
            .BeEmpty(
                "conformance/glossary.schema.json accepts every glossary a lexicon elaborates to"
            );
    }

    [GeneratedRegex(
        @"\A#\s*expect\s+(?<line>\d+):(?<words>.*)\z",
        RegexOptions.None,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex Expect { get; }
}
