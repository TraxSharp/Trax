using System.Text.RegularExpressions;
using AwesomeAssertions;
using HotChocolate.Language;
using Trax.Samples.ContractSchema.E2E.Fixtures;
using Trax.Samples.ContractSchema.Widgets.Auth;

namespace Trax.Samples.ContractSchema.E2E;

/// <summary>Widgets serves Tracker's file as written, and answers it as Tracker's client expects.</summary>
[TestFixture]
[NonParallelizable]
public partial class TrackerContractTests
{
    private WidgetsFactory? _host;

    private WidgetsFactory Widgets => _host ??= new WidgetsFactory();

    [TearDown]
    public async Task Stop()
    {
        if (_host is not null)
            await _host.DisposeAsync().ConfigureAwait(false);
        _host = null;
    }

    [Test]
    public async Task The_served_schema_is_trackers_file_as_written()
    {
        using var http = new HttpClient();
        var served = await http.GetStringAsync(
                new Uri(Widgets.Tracker + "?sdl"),
                CancellationToken.None
            )
            .ConfigureAwait(false);
        var file = await File.ReadAllTextAsync(
                Path.Combine(AppContext.BaseDirectory, "contracts", "tracker.graphql"),
                CancellationToken.None
            )
            .ConfigureAwait(false);

        Normalize(served).Should().Be(Normalize(file));
    }

    [Test]
    public async Task Discovery_answers_anyone()
    {
        var answer = await Raw.PostAsync(
            Widgets,
            "{ server { name version features } }",
            apiKey: null
        );

        answer
            .GetProperty("data")
            .GetProperty("server")
            .GetRawText()
            .Should()
            .Be("""{"name":"Widgets","version":1,"features":["items","filing","sessions"]}""");
    }

    [Test]
    public async Task An_item_needs_a_signed_in_caller_and_tells_anyone_else_to_sign_in()
    {
        const string query =
            """{ item(owner: "acme", repo: "widgets", number: 7) { kind title notes { label } } }""";

        var signedIn = await Raw.PostAsync(Widgets, query, DemoKeys.KimKey);
        var anonymous = await Raw.PostAsync(Widgets, query, apiKey: null);

        signedIn
            .GetProperty("data")
            .GetProperty("item")
            .GetProperty("kind")
            .GetString()
            .Should()
            .Be("PULL_REQUEST");
        Raw.FirstCode(anonymous).Should().Be("UNAUTHENTICATED");
    }

    [Test]
    public async Task Filing_twice_with_one_key_files_once_and_answers_the_first_answer()
    {
        const string mutation = """
            mutation { fileWork(input: { idempotencyKey: "kim-file-1", title: "Count the green widgets", kind: ISSUE }) { url title } }
            """;

        var first = await Raw.PostAsync(Widgets, mutation, DemoKeys.KimKey);
        var second = await Raw.PostAsync(Widgets, mutation, DemoKeys.KimKey);
        var other = await Raw.PostAsync(
            Widgets,
            mutation.Replace("kim-file-1", "kim-file-2", StringComparison.Ordinal),
            DemoKeys.KimKey
        );

        second.GetProperty("data").GetRawText().Should().Be(first.GetProperty("data").GetRawText());
        other
            .GetProperty("data")
            .GetRawText()
            .Should()
            .NotBe(first.GetProperty("data").GetRawText(), "a new key files again");
    }

    [Test]
    public async Task A_session_shows_what_the_machine_lets_the_caller_do_next()
    {
        const string read = """{ session(id: "s1") { state actions } }""";

        var before = await Raw.PostAsync(Widgets, read, DemoKeys.KimKey);
        await Raw.PostAsync(
            Widgets,
            """mutation { joinSession(input: { idempotencyKey: "kim-join", session: "s1" }) { id } }""",
            DemoKeys.KimKey
        );
        var after = await Raw.PostAsync(Widgets, read, DemoKeys.KimKey);

        before
            .GetProperty("data")
            .GetProperty("session")
            .GetRawText()
            .Should()
            .Be("""{"state":"LISTED","actions":["JOIN"]}""");
        after
            .GetProperty("data")
            .GetProperty("session")
            .GetRawText()
            .Should()
            .Be("""{"state":"JOINED","actions":["LEAVE","CONTRIBUTE"]}""");
    }

    /// <summary>The definitions in a fixed order, without the cost analyzer's own <c>@cost</c> annotations.</summary>
    private static string Normalize(string sdl) =>
        string.Join(
            '\n',
            Utf8GraphQLParser
                .Parse(sdl)
                .Definitions.Where(d => d is not DirectiveDefinitionNode { Name.Value: "cost" })
                .Select(d => CostAnnotation.Replace(d.ToString(indented: false), string.Empty))
                .Order(StringComparer.Ordinal)
        );

    [GeneratedRegex(
        @" @cost\(weight: ""[0-9.]+""\)",
        RegexOptions.None,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex CostAnnotation { get; }
}
