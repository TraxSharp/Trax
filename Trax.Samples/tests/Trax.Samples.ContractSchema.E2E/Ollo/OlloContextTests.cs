using System.Text.RegularExpressions;
using AwesomeAssertions;
using HotChocolate.Language;
using HotChocolate.Subscriptions;
using Microsoft.Extensions.DependencyInjection;
using Trax.Api.GraphQL.Contracts;
using Trax.Client;
using Trax.Core.Extensions;
using Trax.Samples.ContractSchema.E2E.Ollo.Client;

namespace Trax.Samples.ContractSchema.E2E.Ollo;

/// <summary>
/// Ollo's <c>ollo-context.graphql</c>, copied unchanged, served by a Trax host through what
/// <c>trax generate --contract</c> wrote from it, and called through the client
/// <c>trax client --schema</c> wrote from it: every field, the sign-in Ollo expects, a repeated
/// key, and the push with its refusal.
/// </summary>
[TestFixture]
[NonParallelizable]
public partial class OlloContextTests
{
    private OlloHost? _host;

    private OlloHost Host => _host.NotNull();

    [SetUp]
    public async Task Start() => _host = await OlloHost.StartAsync().ConfigureAwait(false);

    [TearDown]
    public async Task Stop()
    {
        if (_host is not null)
            await _host.DisposeAsync().ConfigureAwait(false);
        _host = null;
    }

    [Test]
    public async Task The_served_schema_is_ollos_file_as_published()
    {
        using var http = new HttpClient();
        var served = await http.GetStringAsync(
                new Uri(Host.Endpoint + "?sdl"),
                CancellationToken.None
            )
            .ConfigureAwait(false);
        var file = WithoutComments(
            await File.ReadAllTextAsync(
                    Path.Combine(AppContext.BaseDirectory, "contracts", "ollo-context.graphql"),
                    CancellationToken.None
                )
                .ConfigureAwait(false)
        );

        // Ollo's file wraps three descriptions over lines, which HotChocolate's parser refuses, so the
        // file is compared as text: its strings taken out for the structure, and read for the descriptions.
        var definitions = Served(served);
        Structure(definitions)
            .Should()
            .Be(
                Structure(
                    Utf8GraphQLParser.Parse(StringLiteral.Replace(file, string.Empty)).Definitions
                ),
                "every type, field, argument and nullability is the file's"
            );
        Descriptions(definitions)
            .Should()
            .Equal(DescriptionsOfText(file), "every description says what the file says");
    }

    [Test]
    public async Task Every_query_answers_a_signed_in_caller()
    {
        using var kim = new OlloCallerClient(Host, "kim");
        var ollo = kim.Ollo;

        (await ollo.ServerAsync().ConfigureAwait(false))
            .Data.NotNull()
            .Server.Version.Should()
            .Be(2);
        (await ollo.MeAsync().ConfigureAwait(false)).Data.NotNull().Me.Login.Should().Be("kim");
        (await ollo.RepositoriesAsync().ConfigureAwait(false))
            .Data.NotNull()
            .Repositories.Should()
            .ContainSingle();
        (
            await ollo.ItemAsync(
                    new()
                    {
                        Owner = "acme",
                        Repo = "widgets",
                        Number = 7,
                    }
                )
                .ConfigureAwait(false)
        ).Data.NotNull().Item.NotNull().Kind.Should().Be(ItemKind.PullRequest);
        var unknown = await ollo.ItemAsync(
                new()
                {
                    Owner = "acme",
                    Repo = "widgets",
                    Number = 8,
                }
            )
            .ConfigureAwait(false);
        unknown.Errors.Should().BeEmpty("null is the train's answer, not a failure");
        unknown
            .Data.NotNull()
            .Item.Should()
            .BeNull("a nullable field answers null for an item the server doesn't know");
        (await ollo.BriefAsync().ConfigureAwait(false))
            .Data.NotNull()
            .Brief.Items.Should()
            .BeEmpty();
        (await ollo.FilingOffersAsync().ConfigureAwait(false))
            .Data.NotNull()
            .FilingOffers.Should()
            .ContainSingle();
        (await ollo.SessionAsync(new() { Id = "nowhere" }).ConfigureAwait(false))
            .Data.NotNull()
            .Session.Should()
            .BeNull();
    }

    [Test]
    public async Task Every_mutation_answers_a_signed_in_caller()
    {
        using var kim = new OlloCallerClient(Host, "kim");
        var ollo = kim.Ollo;

        (
            await ollo.AnswerAsync(
                    new()
                    {
                        Input = new()
                        {
                            IdempotencyKey = "a-1",
                            Question = "q1",
                            Answers = [],
                        },
                    }
                )
                .ConfigureAwait(false)
        ).Data.NotNull().Answer.Outcome.Should().Be(SendOutcome.Answered);
        (await ollo.FileAsync(new() { Input = Filing("f-1") }).ConfigureAwait(false))
            .Data.NotNull()
            .File.Url.Should()
            .NotBeNull();
        var joined = (
            await ollo.JoinSessionAsync(new() { Input = Joining("j-1") }).ConfigureAwait(false)
        )
            .Data.NotNull()
            .JoinSession.Session.NotNull();
        joined.Participation.Should().Be(Participation.Joined);
        joined.Actions.Should().Equal(SessionAction.Leave, SessionAction.Contribute);
        var participant = joined.Participant.NotNull();
        (
            await ollo.ContributeAsync(
                    new()
                    {
                        Input = new()
                        {
                            IdempotencyKey = "c-1",
                            Session = OlloDesk.SessionId,
                            Participant = participant,
                            Kind = ContributionKind.Comment,
                            Text = "Green ones first.",
                        },
                    }
                )
                .ConfigureAwait(false)
        ).Data.NotNull().Contribute.Outcome.Should().Be(SendOutcome.Sent);
        (
            await ollo.LeaveSessionAsync(
                    new()
                    {
                        Input = new()
                        {
                            IdempotencyKey = "l-1",
                            Session = OlloDesk.SessionId,
                            Participant = participant,
                        },
                    }
                )
                .ConfigureAwait(false)
        ).Data.NotNull().LeaveSession.Session.NotNull().Participation.Should().Be(Participation.Left);
    }

    [Test]
    public async Task Discovery_answers_anyone_and_anything_else_tells_them_to_sign_in()
    {
        using var nobody = new OlloCallerClient(Host, login: null);

        var server = await nobody.Ollo.ServerAsync().ConfigureAwait(false);
        var me = await nobody.Ollo.MeAsync().ConfigureAwait(false);

        server.Data.NotNull().Server.Name.Should().Be("Widgets");
        me.Errors.Should()
            .ContainSingle()
            .Which.Code.Should()
            .Be("UNAUTHENTICATED", "Ollo renews once, then asks the person to sign in");
    }

    [Test]
    public async Task A_repeated_idempotency_key_files_once_and_answers_the_first_answer()
    {
        using var kim = new OlloCallerClient(Host, "kim");

        var first = await kim
            .Ollo.FileAsync(new() { Input = Filing("f-same") })
            .ConfigureAwait(false);
        var again = await kim
            .Ollo.FileAsync(new() { Input = Filing("f-same") })
            .ConfigureAwait(false);

        Host.Desk.Filed.Should().Be(1, "a repeated key does nothing again");
        again.Data.NotNull().File.Url.Should().Be(first.Data.NotNull().File.Url);
    }

    [Test]
    public async Task A_joined_caller_is_pushed_the_session_when_someone_else_joins()
    {
        using var kim = new OlloCallerClient(Host, "kim");
        using var sam = new OlloCallerClient(Host, "sam");
        var participant = (
            await kim
                .Ollo.JoinSessionAsync(new() { Input = Joining("kim-join") })
                .ConfigureAwait(false)
        )
            .Data.NotNull()
            .JoinSession.Session.NotNull()
            .Participant.NotNull();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));

        var stream = kim
            .Ollo.SessionChangedAsync(
                new() { Id = OlloDesk.SessionId, Participant = participant },
                timeout.Token
            )
            .GetAsyncEnumerator(timeout.Token);
        try
        {
            var next = stream.MoveNextAsync().AsTask();
            await sam
                .Ollo.JoinSessionAsync(new() { Input = Joining("sam-join") }, timeout.Token)
                .ConfigureAwait(false);
            await PumpUntilAsync(next, timeout.Token).ConfigureAwait(false);

            (await next.ConfigureAwait(false)).Should().BeTrue();
            stream
                .Current.Should()
                .BeOfType<TraxStreamEvent<SessionChangedResult>.Next>()
                .Which.Data.SessionChanged.People.Should()
                .Equal("kim", "sam");
        }
        finally
        {
            await stream.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Test]
    public async Task A_caller_who_has_not_joined_is_refused_the_push_and_reads_the_session_instead()
    {
        using var sam = new OlloCallerClient(Host, "sam");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));

        TraxStreamEvent<SessionChangedResult>? last = null;
        await foreach (
            var e in sam
                .Ollo.SessionChangedAsync(
                    new() { Id = OlloDesk.SessionId, Participant = "s1:sam" },
                    timeout.Token
                )
                .ConfigureAwait(false)
        )
            last = e;
        var read = await sam
            .Ollo.SessionAsync(new() { Id = OlloDesk.SessionId }, timeout.Token)
            .ConfigureAwait(false);

        last.Should()
            .BeOfType<TraxStreamEvent<SessionChangedResult>.Ended>()
            .Which.Reason.Should()
            .Be(TraxStreamEndReason.Refused);
        var session = read.Data.NotNull().Session.NotNull();
        session.Participation.Should().Be(Participation.Listed);
    }

    private static FileInput Filing(string key) =>
        new()
        {
            IdempotencyKey = key,
            How = "issue",
            Kind = FilingKind.Action,
            Repository = "acme/widgets",
            Title = "Count the green widgets",
            Text = "Kim will count them by Friday.",
            Meeting = "Widgets weekly",
            Date = "2026-12-04",
        };

    private static JoinInput Joining(string key) =>
        new()
        {
            IdempotencyKey = key,
            Session = OlloDesk.SessionId,
            Meeting = "Widgets weekly",
            Date = "2026-12-04",
        };

    /// <summary>Tells the session's followers it changed until the first push arrives.</summary>
    private async Task PumpUntilAsync(Task<bool> next, CancellationToken ct)
    {
        var sender = Host.Services.GetRequiredService<ITopicEventSender>();
        while (!next.IsCompleted && !ct.IsCancellationRequested)
        {
            await sender
                .SendAsync(OlloDesk.TopicOf(OlloDesk.SessionId), new ContractTopicEvent("test"), ct)
                .ConfigureAwait(false);
            // allowed-delay: re-send interval, bounded by the test's timeout; WhenAny wakes the
            // instant the push arrives.
            await Task.WhenAny(next, Task.Delay(100, ct)).ConfigureAwait(false);
        }
    }

    /// <summary>The served schema's definitions, without the cost analyzer's own <c>@cost</c>.</summary>
    private static List<IDefinitionNode> Served(string sdl) =>
        Utf8GraphQLParser
            .Parse(sdl)
            .Definitions.Where(d => d is not DirectiveDefinitionNode { Name.Value: "cost" })
            .ToList();

    /// <summary>Every type, field, argument and nullability, without descriptions, in a fixed order.</summary>
    private static string Structure(IEnumerable<IDefinitionNode> definitions) =>
        string.Join(
            '\n',
            definitions
                .Select(d =>
                    Collapse(
                        StringLiteral.Replace(
                            CostAnnotation.Replace(d.ToString(indented: false), string.Empty),
                            string.Empty
                        )
                    )
                )
                .Order(StringComparer.Ordinal)
        );

    /// <summary>Every description the served schema has, its whitespace collapsed.</summary>
    private static List<string> Descriptions(IEnumerable<IDefinitionNode> definitions) =>
        definitions.SelectMany(Strings).Select(Collapse).Order(StringComparer.Ordinal).ToList();

    // A directive's arguments are not descriptions: the cost analyzer's @cost weights are strings.
    private static IEnumerable<string> Strings(ISyntaxNode node) =>
        node switch
        {
            DirectiveNode => [],
            StringValueNode text => [text.Value],
            _ => node.GetNodes().SelectMany(Strings),
        };

    /// <summary>Every description in the file, as its author wrote it, its whitespace collapsed.</summary>
    private static List<string> DescriptionsOfText(string sdl) =>
        StringLiteral
            .Matches(sdl)
            .Select(m => Collapse(m.Value.Trim('"')))
            .Order(StringComparer.Ordinal)
            .ToList();

    /// <summary>The file without its comment lines, whose quotes are not descriptions.</summary>
    private static string WithoutComments(string sdl) =>
        string.Join('\n', sdl.Split('\n').Where(line => !line.TrimStart().StartsWith('#')));

    private static string Collapse(string text) => Whitespace.Replace(text, " ").Trim();

    [GeneratedRegex(
        "\"\"\"[\\s\\S]*?\"\"\"|\"(?:[^\"\\\\]|\\\\.)*\"",
        RegexOptions.None,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex StringLiteral { get; }

    [GeneratedRegex(@"\s+", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Whitespace { get; }

    [GeneratedRegex(
        @" @cost\(weight: ""[0-9.]+""\)",
        RegexOptions.None,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex CostAnnotation { get; }
}
