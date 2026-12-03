using AwesomeAssertions;
using Trax.Cli.Commands;
using Trax.Cli.Tests.Fakes;
using Trax.Core.Decisions;
using Trax.Effect.Decisions.SystemOne;
using Trax.StateMachine.Persistence.Decisions;

namespace Trax.Cli.Tests.UnitTests;

/// <summary>
/// <c>trax machine eval</c> asks a decider every case the features label for a decision and records the answers beside
/// them; <c>--check</c> asks nothing, and fails when a recorded answer is stale or a decision is under its
/// <c>Eval: at least</c> floor. A scripted decider stands in for the model, so nothing here reaches the network.
/// </summary>
public class MachineEvalCommandTests
{
    private const string Lexicon = """
        Version: 1

        Actor: customer "a customer"
          Any signed-in

        Decision: ticket-route "Which team should handle this support ticket?"
          About: message
          Option: Refund    "The customer wants their money back for an order." at 0.7 costly
          Option: Escalate  "An outage, a security problem or a legal threat."
          Option: SelfServe "A how-to question the help centre already answers."
          At least: 0.5
          Eval: at least 0.9

        Machine: ticket
          Owned by: customer
          Started by: "has a ticket"
          Context: message is a string
          Context: orderTotal is a number
          State: New        "is new"
          State: Triaging   "is being triaged"
          State: Refunding  "is with refunds"
          State: WithPerson "is with a person"
          State: Escalated  "is escalated"
          State: Answered   "is answered"
          State: Stuck      "is stuck"
          Trigger: Send "sends {message} for an order of {orderTotal} on {subject}"
            Input: message is a string
            Input: orderTotal is a number
            Sets: message, orderTotal

          Decides: ticket-route in Triaging
            Outcome: "the ticket goes to refunds"   when Refund and context orderTotal is at most 200
            Outcome: "the ticket goes to a person"  when Refund
            Outcome: "the ticket is escalated"      when Escalate
            Outcome: "the ticket gets an article"   when SelfServe
            Outcome: "the triage is unsure"         when unsure
            Outcome: "the ticket cannot be triaged" when it fails
            Outcome: "the triage is called off"     when it is called off
        """;

    private static string Sent(
        string name,
        string message,
        string total,
        string outcome,
        string then
    ) =>
        $"""

              Scenario: {name}
                When Ada sends "{message}" for an order of "{total}" on her ticket
                Then Ada's ticket is being triaged
                When {outcome}
                Then Ada's ticket {then}
            """;

    // Five labelled cases (two of them an outline's rows) and two that are not cases: a failure and a call-off say
    // nothing about judgment.
    private static readonly string Feature =
        """
            Feature: Triage
              Background:
                Given Ada is a customer
                And Ada has a ticket
            """
        + Sent(
            "A small refund goes to refunds",
            "please refund order 1234",
            "50",
            "the ticket goes to refunds",
            "is with refunds"
        )
        + Sent(
            "A refund over the limit goes to a person",
            "refund for order 500 please",
            "500",
            "the ticket goes to a person",
            "is with a person"
        )
        + Sent(
            "An unclear ticket is unsure",
            "hello",
            "50",
            "the triage is unsure",
            "is with a person"
        )
        + Sent(
            "A failed triage is stuck",
            "please refund order 1234",
            "50",
            "the ticket cannot be triaged",
            "is stuck"
        )
        + Sent(
            "A triage called off is stuck",
            "please refund order 1234",
            "50",
            "the triage is called off",
            "is stuck"
        )
        + """


              Scenario Outline: A ticket that is not a refund
                When Ada sends "<message>" for an order of "0" on her ticket
                Then Ada's ticket is being triaged
                When <outcome>
                Then Ada's ticket <then>

                Examples:
                  | message                     | outcome                    | then          |
                  | the site is down            | the ticket is escalated    | is escalated  |
                  | how to change the password  | the ticket gets an article | is answered   |

            """;

    private const string Model = "triage-1.0";
    private const string Loopback = "http://127.0.0.1:8080/v1/decide";

    private string _dir = "";
    private string Features => Path.Combine(_dir, "features");
    private string FeaturePath => Path.Combine(Features, "tickets.feature");
    private string LexiconPath => Path.Combine(Features, "tickets.lexicon");
    private string AnswersPath => Path.Combine(Features, "tickets.answers");

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), $"trax-eval-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Features);
        File.WriteAllText(LexiconPath, Lexicon);
        File.WriteAllText(FeaturePath, Feature);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_dir, recursive: true);

    // Right about every case but the outage, which it takes for a how-to; unsure of the unclear one, under Refund's bar.
    private static ScriptedDecider Decider() =>
        new ScriptedDecider().Answer(
            "ticket-route",
            request =>
                ((DecisionAbout)request.State).About switch
                {
                    var t when t.Contains("refund", StringComparison.Ordinal) => new ChoiceAnswer(
                        "Refund",
                        0.95
                    ),
                    var t when t.Contains("how to", StringComparison.Ordinal) => new ChoiceAnswer(
                        "SelfServe",
                        0.9
                    ),
                    var t when t.Contains("down", StringComparison.Ordinal) => new ChoiceAnswer(
                        "SelfServe",
                        0.9
                    ),
                    _ => new ChoiceAnswer("Refund", 0.3),
                }
        );

    private Task<CommandOutput> EvalAsync(
        string endpoint = Loopback,
        bool allowRemote = false,
        Func<SystemOneOptions, IDecider>? connect = null
    ) =>
        CommandOutput.OfAsync(
            (stdout, stderr) =>
                MachineEvalCommand.RunAsync(
                    new MachineEvalCommand.Arguments(
                        Features,
                        GlossaryPath: null,
                        Trains: [],
                        Check: false,
                        endpoint,
                        Model,
                        AllowRemote: allowRemote
                    ),
                    stdout,
                    stderr,
                    connect ?? (_ => Decider())
                )
        );

    private Task<CommandOutput> CheckAsync(string? model = null) =>
        CommandOutput.OfAsync(
            (stdout, stderr) =>
                MachineEvalCommand.RunAsync(
                    new MachineEvalCommand.Arguments(
                        Features,
                        GlossaryPath: null,
                        Trains: [],
                        Check: true,
                        Endpoint: null,
                        model
                    ),
                    stdout,
                    stderr,
                    _ => throw new InvalidOperationException("--check asks no decider.")
                )
        );

    private static int LineOf(string text, string needle) =>
        text.Split('\n').ToList().FindIndex(l => l.Contains(needle, StringComparison.Ordinal)) + 1;

    private async Task RecordAsync()
    {
        var eval = await EvalAsync().ConfigureAwait(false);
        eval.ExitCode.Should().Be(0, eval.Stderr);
    }

    private async Task LowerFloorAsync() =>
        await File.WriteAllTextAsync(
                LexiconPath,
                Lexicon.Replace(
                    "Eval: at least 0.9",
                    "Eval: at least 0.8",
                    StringComparison.Ordinal
                )
            )
            .ConfigureAwait(false);

    [Test]
    public async Task Eval_reports_four_of_five_with_the_miss_and_records_no_text()
    {
        var eval = await EvalAsync().ConfigureAwait(false);

        eval.ExitCode.Should().Be(0, eval.Stderr);
        eval.Stdout.Should()
            .Contain(
                "ticket-route: 4 of 5 routed as the features say (0.80); Eval: at least 0.9 is not met."
            )
            .And.Contain("  Escalate: 0 of 1")
            .And.Contain("  Refund: 2 of 2")
            .And.Contain("  unsure: 1 of 1")
            .And.Contain(
                string.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"  miss tickets.feature:{LineOf(Feature, "| the site is down")} 'A ticket that is not a refund': "
                )
                    + "expected 'the ticket is escalated' (Escalate), got 'the ticket gets an article' (SelfServe at 0.90)"
            )
            .And.Contain(
                "the bar 0.7 on Refund held back 1 answer(s) as unsure: 1 would have gone wrong without it"
            )
            .And.Contain("wrote tickets.answers");
        var answers = await File.ReadAllTextAsync(AnswersPath).ConfigureAwait(false);
        answers
            .Should()
            .NotContain("refund order")
            .And.NotContain("the site is down")
            .And.NotContain("hello");
        answers.Should().Contain($"\"model\": \"{Model}\"").And.Contain("\"textSha256\"");
        answers.Split("\"decision\"").Length.Should().Be(6, "five cases are recorded");
    }

    [Test]
    public async Task Check_fails_on_the_floor_and_passes_once_it_is_lowered()
    {
        await RecordAsync().ConfigureAwait(false);

        var under = await CheckAsync().ConfigureAwait(false);
        await LowerFloorAsync().ConfigureAwait(false);
        var over = await CheckAsync().ConfigureAwait(false);

        under.ExitCode.Should().Be(1);
        under.Stderr.Should().Contain("below its Eval: at least 0.9");
        over.ExitCode.Should().Be(0, over.Stderr);
        over.Stdout.Should().Contain("Eval: at least 0.8 is met.");
    }

    [Test]
    public async Task Check_fails_once_an_option_is_reworded()
    {
        await LowerFloorAsync().ConfigureAwait(false);
        await RecordAsync().ConfigureAwait(false);
        var lexicon = await File.ReadAllTextAsync(LexiconPath).ConfigureAwait(false);
        await File.WriteAllTextAsync(
                LexiconPath,
                lexicon.Replace(
                    "An outage, a security problem or a legal threat.",
                    "An outage or a legal threat.",
                    StringComparison.Ordinal
                )
            )
            .ConfigureAwait(false);

        var check = await CheckAsync().ConfigureAwait(false);

        check.ExitCode.Should().Be(1);
        check.Stderr.Should().Contain("was answered for another question");
    }

    [Test]
    public async Task Check_fails_for_another_model_and_passes_for_the_one_that_answered()
    {
        await LowerFloorAsync().ConfigureAwait(false);
        await RecordAsync().ConfigureAwait(false);

        var same = await CheckAsync(Model).ConfigureAwait(false);
        var other = await CheckAsync("triage-2.0").ConfigureAwait(false);

        same.ExitCode.Should().Be(0, same.Stderr);
        other.ExitCode.Should().Be(1);
        other.Stderr.Should().Contain($"was answered by the model '{Model}', not 'triage-2.0'");
    }

    [Test]
    public async Task Check_fails_once_a_message_is_edited()
    {
        await LowerFloorAsync().ConfigureAwait(false);
        await RecordAsync().ConfigureAwait(false);
        await File.WriteAllTextAsync(
                FeaturePath,
                Feature.Replace(
                    "refund for order 500 please",
                    "refund for order 501 please",
                    StringComparison.Ordinal
                )
            )
            .ConfigureAwait(false);

        var check = await CheckAsync().ConfigureAwait(false);

        check.ExitCode.Should().Be(1);
        check.Stderr.Should().Contain("was answered for other text");
    }

    [Test]
    public async Task Check_fails_once_a_scenario_is_added_or_an_outline_row_changes()
    {
        await LowerFloorAsync().ConfigureAwait(false);
        await RecordAsync().ConfigureAwait(false);
        await File.WriteAllTextAsync(
                FeaturePath,
                Feature.Replace("the site is down ", "the site is dead ", StringComparison.Ordinal)
                    + Sent(
                        "Another small refund",
                        "refund order 99 please",
                        "20",
                        "the ticket goes to refunds",
                        "is with refunds"
                    )
                    + "\n"
            )
            .ConfigureAwait(false);

        var check = await CheckAsync().ConfigureAwait(false);

        check.ExitCode.Should().Be(1);
        check
            .Stderr.Should()
            .Contain("'Another small refund' reaches ticket-route and no answer is recorded for it")
            .And.Contain("is no longer a case the features hold");
    }

    [Test]
    public async Task Check_with_no_answers_recorded_fails()
    {
        var check = await CheckAsync().ConfigureAwait(false);

        check.ExitCode.Should().Be(1);
        check.Stderr.Should().Contain("no answers recorded");
    }

    [Test]
    public async Task An_endpoint_off_this_machine_is_refused_without_allow_remote()
    {
        var connected = 0;
        Func<SystemOneOptions, IDecider> connect = _ =>
        {
            connected++;
            return Decider();
        };

        var refused = await EvalAsync("https://decider.example.com/v1/decide", connect: connect)
            .ConfigureAwait(false);
        var allowed = await EvalAsync(
                "https://decider.example.com/v1/decide",
                allowRemote: true,
                connect: connect
            )
            .ConfigureAwait(false);

        refused.ExitCode.Should().Be(1);
        refused.Stderr.Should().Contain("is not on this machine").And.Contain("--allow-remote");
        allowed.ExitCode.Should().Be(0, allowed.Stderr);
        connected.Should().Be(1, "the refused run never makes a decider");
    }

    private Task<CommandOutput> EvalFromAssemblyAsync(
        string? deciderType,
        string? endpoint = null,
        string? assembly = null
    ) =>
        CommandOutput.OfAsync(
            (stdout, stderr) =>
                MachineEvalCommand.RunAsync(
                    new MachineEvalCommand.Arguments(
                        Features,
                        GlossaryPath: null,
                        Trains: [],
                        Check: false,
                        endpoint,
                        Model,
                        DeciderAssembly: assembly ?? typeof(RouteKeywordsDecider).Assembly.Location,
                        DeciderType: deciderType
                    ),
                    stdout,
                    stderr,
                    _ => throw new InvalidOperationException("--decider asks no System One.")
                )
        );

    [Test]
    public async Task Eval_asks_a_decider_from_an_assembly_and_records_the_model_it_names()
    {
        var eval = await EvalFromAssemblyAsync(typeof(RouteKeywordsDecider).FullName)
            .ConfigureAwait(false);

        eval.ExitCode.Should().Be(0, eval.Stderr);
        eval.Stdout.Should()
            .Contain("ticket-route: 5 of 5 routed as the features say (1.00)")
            .And.Contain("wrote tickets.answers");
        var answers = await File.ReadAllTextAsync(AnswersPath).ConfigureAwait(false);
        answers.Should().Contain($"\"model\": \"{RouteKeywordsDecider.Model}\"");
        var check = await CheckAsync(RouteKeywordsDecider.Model).ConfigureAwait(false);
        check.ExitCode.Should().Be(0, check.Stderr);
    }

    [Test]
    public async Task An_assembly_with_several_deciders_is_refused_until_one_is_named()
    {
        var eval = await EvalFromAssemblyAsync(deciderType: null).ConfigureAwait(false);

        eval.ExitCode.Should().Be(1);
        eval.Stderr.Should()
            .Contain("--decider-type")
            .And.Contain(typeof(RouteKeywordsDecider).FullName)
            .And.Contain(typeof(RefusingDecider).FullName);
        File.Exists(AnswersPath).Should().BeFalse();
    }

    [TestCase("Trax.Cli.Tests.Fakes.NoSuchDecider", "is not a decider")]
    [TestCase("Ingest.Contracts.FetchOutput", "is not a decider")]
    public async Task A_decider_type_the_assembly_does_not_hold_is_refused(
        string type,
        string problem
    )
    {
        var eval = await EvalFromAssemblyAsync(type).ConfigureAwait(false);

        eval.ExitCode.Should().Be(1);
        eval.Stderr.Should().Contain(problem).And.Contain(type);
    }

    [Test]
    public async Task A_decider_assembly_that_does_not_exist_is_refused()
    {
        var eval = await EvalFromAssemblyAsync(
                deciderType: null,
                assembly: Path.Combine(_dir, "missing.dll")
            )
            .ConfigureAwait(false);

        eval.ExitCode.Should().Be(1);
        eval.Stderr.Should().Contain("missing.dll");
    }

    [Test]
    public async Task An_endpoint_and_a_decider_assembly_together_are_refused()
    {
        var eval = await EvalFromAssemblyAsync(typeof(RouteKeywordsDecider).FullName, Loopback)
            .ConfigureAwait(false);

        eval.ExitCode.Should().Be(1);
        eval.Stderr.Should().Contain("--endpoint").And.Contain("--decider");
        File.Exists(AnswersPath).Should().BeFalse();
    }

    private Task<CommandOutput> FromGherkinAsync(bool check) =>
        CommandOutput.OfAsync(
            (stdout, stderr) =>
                MachineCommand.RunFromGherkinAsync(
                    Features,
                    glossaryPath: null,
                    Path.Combine(_dir, "machines"),
                    check,
                    stdout,
                    stderr
                )
        );

    [Test]
    public async Task From_gherkin_check_fails_on_a_stale_answers_file()
    {
        await LowerFloorAsync().ConfigureAwait(false);
        var derived = await FromGherkinAsync(check: false).ConfigureAwait(false);
        derived.ExitCode.Should().Be(0, derived.Stderr);
        await RecordAsync().ConfigureAwait(false);

        var fresh = await FromGherkinAsync(check: true).ConfigureAwait(false);
        await File.WriteAllTextAsync(
                FeaturePath,
                Feature.Replace(
                    "refund for order 500 please",
                    "refund for order 501 please",
                    StringComparison.Ordinal
                )
            )
            .ConfigureAwait(false);
        var stale = await FromGherkinAsync(check: true).ConfigureAwait(false);

        fresh.ExitCode.Should().Be(0, fresh.Stderr);
        stale.ExitCode.Should().Be(1);
        stale
            .Stderr.Should()
            .Contain("was answered for other text")
            .And.Contain("trax machine eval");
    }
}
