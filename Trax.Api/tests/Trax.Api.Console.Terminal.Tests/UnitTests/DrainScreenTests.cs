using AwesomeAssertions;
using Terminal.Gui.Input;
using Terminal.Gui.Views;
using Trax.Api.Console.Terminal.Checks;
using Trax.Api.Console.Terminal.Screens;
using Trax.Api.Console.Terminal.Tests.Fakes;
using Trax.Client;

namespace Trax.Api.Console.Terminal.Tests.UnitTests;

/// <summary>
/// The drain tab, as the browser console's drain panel: the state, who set it and the busy list show, and Drain and
/// Resume send the DrainHosts and ResumeHosts documents once confirmed.
/// </summary>
[TestFixture]
[NonParallelizable]
public class DrainScreenTests
{
    private const string Drained = """
        {"operations":{"config":{"drain":{"drained":true,"until":"2026-12-03T18:00:00Z",
          "startedAt":"2026-12-03T17:00:00Z","startedBy":"alice","busyTotal":3,"busy":[
          {"kind":"run","id":"4812","name":"SendInvoice","state":"InProgress","since":"2026-12-03T16:59:00Z","host":"web-2"},
          {"kind":"instance","id":"Order/a1","name":"Order","state":"Placed, effect in flight","since":"2026-12-03T16:58:00Z","host":null}]}}}}
        """;

    private const string NotDrained = """
        {"operations":{"config":{"drain":{"drained":false,"until":null,"startedAt":null,"startedBy":null,
          "busyTotal":0,"busy":[]}}}}
        """;

    private FakeHost _host = new();
    private ScriptedPrompts _prompts = new();
    private TerminalHarness? _terminal;
    private DrainScreen? _screen;
    private readonly List<string> _status = [];

    private async Task Open(string drain)
    {
        _host = new FakeHost()
            .Answer("Drain", drain)
            .Answer(
                "DrainHosts",
                """{"operations":{"config":{"drain":{"success":true,"message":"Drained for 30 minutes."}}}}"""
            )
            .Answer(
                "ResumeHosts",
                """{"operations":{"config":{"resume":{"success":true,"message":"Resumed."}}}}"""
            );
        _prompts = new ScriptedPrompts();
        (_terminal, _) = await TerminalHarness
            .StartAsync(app =>
            {
                var context = new ConsoleContext(
                    app,
                    new TraxClient(_host),
                    new Uri("https://ops.example.com/trax/graphql"),
                    _prompts
                )
                {
                    Status = _status.Add,
                };
                _screen = new DrainScreen(context);
                var window = new Window();
                window.Add(_screen);
                return window;
            })
            .ConfigureAwait(false);
        await _terminal.OnUi(_screen.NotNull().Refresh).ConfigureAwait(false);
        await _terminal
            .Until(() => _screen.NotNull().Drain is not null, "the drain is read")
            .ConfigureAwait(false);
        await _terminal.OnUi(() => _screen.NotNull().SetFocus()).ConfigureAwait(false);
    }

    [TearDown]
    public async Task Close()
    {
        if (_terminal is not null)
            await _terminal.DisposeAsync();
        _terminal = null;
    }

    [Test]
    public async Task A_drain_shows_until_when_who_set_it_and_what_is_busy()
    {
        await Open(Drained);

        await _terminal.NotNull().UntilShown("Drained until 2026-12-03 18:00:00, set by alice");
        var screen = await _terminal.NotNull().Screen();
        screen.Should().Contain("Busy: 3 items, the first 2 shown");
        screen.Should().Contain("4812").And.Contain("SendInvoice").And.Contain("web-2");
        screen.Should().Contain("State machine").And.Contain("Order/a1");
    }

    [Test]
    public async Task No_drain_says_every_host_takes_work()
    {
        await Open(NotDrained);

        await _terminal.NotNull().UntilShown("Not drained: every host starts work as usual.");
        (await _terminal.NotNull().Screen()).Should().Contain("Nothing is busy");
    }

    [Test]
    public async Task Drain_sends_the_minutes_given_once_confirmed()
    {
        await Open(NotDrained);
        _prompts.Forms.Enqueue(["30"]);
        _prompts.Choices.Enqueue(0);

        await _terminal.NotNull().Press(Key.D);
        await _terminal
            .NotNull()
            .Until(() => _host.Sent("DrainHosts").Count == 1, "the drain is sent");

        _host.Sent("DrainHosts")[0]["minutes"].NotNull().GetValue<int>().Should().Be(30);
        _prompts
            .Asked.Should()
            .Contain(a =>
                a.StartsWith("Drain every host: For 30 minutes", StringComparison.Ordinal)
            );
        await _terminal
            .NotNull()
            .Until(() => _host.Sent("Drain").Count >= 2, "the drain is read again after it");
        await _terminal
            .NotNull()
            .Until(() => _status.Contains("Drain: Drained for 30 minutes."), "the outcome is said");
    }

    [Test]
    public async Task Drain_is_not_sent_when_cancelled_or_the_minutes_are_wrong()
    {
        await Open(NotDrained);
        _prompts.Forms.Enqueue(["0"]);
        await _terminal.NotNull().Press(Key.D);
        _prompts.Forms.Enqueue(["30"]);
        _prompts.Choices.Enqueue(item: null);
        await _terminal.NotNull().Press(Key.D);
        await _terminal.NotNull().OnUi(() => { });

        _host.Sent("DrainHosts").Should().BeEmpty();
        _prompts.Asked.Should().Contain("Drain: A drain lasts from 1 to 1440 minutes.");
        _prompts
            .Asked.Should()
            .Contain(
                a => a.StartsWith("Drain every host: For 30 minutes", StringComparison.Ordinal),
                "the cancelled press was asked to confirm, rather than sent with no question"
            );
        _status.Should().NotContain("Drain: sending...");
    }

    [Test]
    public async Task Resume_sends_the_resume_once_confirmed()
    {
        await Open(Drained);
        _prompts.Choices.Enqueue(0);

        await _terminal.NotNull().Press(Key.U);
        await _terminal
            .NotNull()
            .Until(() => _host.Sent("ResumeHosts").Count == 1, "the resume is sent");

        _prompts
            .Asked.Should()
            .Contain(a => a.StartsWith("Resume every host:", StringComparison.Ordinal));
        _host.Sent("DrainHosts").Should().BeEmpty();
    }

    [Test]
    public async Task Resume_without_a_drain_sends_nothing()
    {
        await Open(NotDrained);

        await _terminal.NotNull().Press(Key.U);
        await _terminal.NotNull().OnUi(() => { });

        _host.Sent("ResumeHosts").Should().BeEmpty();
        _status.Should().Contain("Not drained; d drains.");
    }

    [TestCase("20", 20)]
    [TestCase(" 1440 ", 1440)]
    [TestCase("1441", null)]
    [TestCase("0", null)]
    [TestCase("-5", null)]
    [TestCase("1.5", null)]
    [TestCase("", null)]
    [TestCase("٣", null)]
    public void Minutes_are_a_whole_number_from_1_to_1440(string typed, int? expected) =>
        DrainScreen.ParseMinutes(typed).Minutes.Should().Be(expected);

    [Test]
    public async Task The_main_window_has_a_drain_tab_read_with_the_rest()
    {
        var host = HostData.Console().Answer("Drain", Drained);
        var (terminal, window) = await TerminalHarness.StartAsync(app => new MainWindow(
            new ConsoleContext(
                app,
                new TraxClient(host),
                new Uri("https://ops.example.com/trax/graphql")
            ),
            state: null,
            banner: "ready"
        ));
        await using var _ = terminal;

        await terminal.Until(() => host.Sent("Drain").Count >= 1, "the drain is read at start");
        await terminal.Press(Key.D6);
        (await terminal.OnUi(() => window.DrainTab.HasFocus)).Should().BeTrue("6 is the drain tab");
        await terminal.UntilShown("set by alice");
    }

    [Test]
    public async Task The_drain_tab_is_read_again_when_the_host_announces_a_drain_change()
    {
        var host = HostData.Console().Answer("Drain", NotDrained);
        var (terminal, _) = await TerminalHarness.StartAsync(app => new MainWindow(
            new ConsoleContext(
                app,
                new TraxClient(host),
                new Uri("https://ops.example.com/trax/graphql")
            ),
            state: null,
            banner: "ready"
        ));
        await using var _ = terminal;
        await terminal.Until(() => host.Sent("Drain").Count >= 1, "the drain is read at start");
        await terminal.Until(() => host.Follows("OnDataChanged"), "changes are followed");
        var before = host.Sent("Drain").Count;

        host.Push(
            "OnDataChanged",
            """{"onDataChanged":{"domain":"SCHEDULER_CONFIG","timestamp":"2026-12-03T17:00:00Z"}}"""
        );

        await terminal.Until(
            () => host.Sent("Drain").Count > before,
            "another operator's drain shows without F5"
        );
    }

    [Test]
    public async Task While_work_is_busy_the_drain_is_read_again_until_nothing_is()
    {
        await Open(Drained);
        var before = _host.Sent("Drain").Count;

        await _terminal.NotNull().OnUi(() => _terminal.NotNull().Time.Advance(DrainScreen.Poll));
        await _terminal
            .NotNull()
            .Until(() => _host.Sent("Drain").Count > before, "the busy list is read again");
    }

    [Test]
    public async Task With_nothing_busy_the_drain_is_not_polled()
    {
        await Open(NotDrained);
        var before = _host.Sent("Drain").Count;

        await _terminal
            .NotNull()
            .OnUi(() => _terminal.NotNull().Time.Advance(DrainScreen.Poll * 3));
        await _terminal.NotNull().OnUi(() => { });

        _host.Sent("Drain").Should().HaveCount(before);
    }
}
