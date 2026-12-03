using System.Collections.ObjectModel;
using System.Globalization;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Trax.Api.Console.Terminal.Lists;
using Trax.Api.Console.Terminal.Operations;

namespace Trax.Api.Console.Terminal.Screens;

/// <summary>
/// The drain, as the browser console's scheduler page shows it: whether the hosts are drained, until when and by whom,
/// the work a drain waits on, read again every <see cref="Poll"/> while any is busy, and Drain (d, for so many minutes)
/// and Resume (u), through the same Drain, DrainHosts and ResumeHosts documents.
/// </summary>
internal sealed class DrainScreen : View
{
    /// <summary>The drain length offered first, in minutes, as the browser console offers it.</summary>
    public const int DefaultMinutes = 20;

    /// <summary>The longest drain the host takes, in minutes (a day).</summary>
    public const int MaxMinutes = 1440;

    private readonly ConsoleContext _context;
    private readonly Label _state;
    private readonly Label _busyHeader;
    private readonly ObservableCollection<string> _busyLines = [];
    private int _loading;
    private bool _polling;

    /// <summary>
    /// How often the drain is read again while work is busy, so the list empties as runs finish: finishing work
    /// announces no drain change.
    /// </summary>
    public static readonly TimeSpan Poll = TimeSpan.FromSeconds(5);

    public DrainScreen(ConsoleContext context)
    {
        _context = context;
        Title = "Drain";
        Width = Dim.Fill();
        Height = Dim.Fill();
        CanFocus = true;

        _state = new Label { Width = Dim.Fill(), Text = "Reading..." };
        _busyHeader = new Label { Y = Pos.Bottom(_state) + 1, Width = Dim.Fill() };
        var busy = new KeyedList
        {
            Y = Pos.Bottom(_busyHeader),
            Width = Dim.Fill(),
            Height = Dim.Fill(),
            Source = new ListWrapper<string>(_busyLines),
        };
        busy.Keys = OnKey;
        Add(_state, _busyHeader, busy);
    }

    /// <summary>The drain as last read; null before the first answer or after a refusal.</summary>
    public DrainResultOperationsConfigDrain? Drain { get; private set; }

    /// <summary>The keys this screen takes, for the status line.</summary>
    public string Help => $"{VimKeys.Help}  d drain  u resume";

    /// <summary>Reads the drain again.</summary>
    public void Refresh()
    {
        var load = Interlocked.Increment(ref _loading);
        Ui.Start(
            _context.App,
            () => _context.Client.DrainAsync(_context.Closed),
            answer =>
            {
                if (load != Volatile.Read(ref _loading))
                    return;
                if (answer.Data?.Operations?.Config.Drain is not { } drain)
                {
                    Drain = null;
                    _state.Text = $"Refused: {TerminalText.Line(answer.Message)}";
                    return;
                }
                Show(drain);
            },
            message => _state.Text = TerminalText.Line(message),
            _context.Closed
        );
    }

    private void Show(DrainResultOperationsConfigDrain drain)
    {
        Drain = drain;
        _state.Text = TerminalText.Line(
            drain.Drained
                ? $"Drained until {Wire.Time(drain.Until)}, set by {SetBy(drain.StartedBy)} at {Wire.Time(drain.StartedAt)}. "
                    + "No host starts new work; u resumes."
                : "Not drained: every host starts work as usual. d drains."
        );
        _busyHeader.Text =
            drain.BusyTotal == 0 ? "Nothing is busy"
            : drain.BusyTotal > drain.Busy.Count
                ? string.Create(
                    CultureInfo.InvariantCulture,
                    $"Busy: {drain.BusyTotal} items, the first {drain.Busy.Count} shown"
                )
            : string.Create(
                CultureInfo.InvariantCulture,
                $"Busy: {drain.BusyTotal} {(drain.BusyTotal == 1 ? "item" : "items")}"
            );
        if (drain.BusyTotal > 0)
            PollSoon();
        _busyLines.Clear();
        foreach (var item in drain.Busy)
            _busyLines.Add(
                TerminalText.Line(
                    $"{(string.Equals(item.Kind, "run", StringComparison.Ordinal) ? "Run" : "State machine"), -13}  {item.Id, -10}  {item.Name}  "
                        + $"{item.State}  since {Wire.Time(item.Since)}  {item.Host ?? "-"}"
                )
            );
    }

    // One read at a time is pending; the answer schedules the next while anything is still busy.
    private void PollSoon()
    {
        if (_polling)
            return;
        _polling = true;
        _context.App.AddTimeout(
            Poll,
            () =>
            {
                _polling = false;
                if (!_context.Closed.IsCancellationRequested)
                    Refresh();
                return false;
            }
        );
    }

    /// <summary>Who set a drain, in words: a deploy, or the operator it names.</summary>
    internal static string SetBy(string? startedBy) =>
        string.IsNullOrEmpty(startedBy) ? "someone"
        : string.Equals(startedBy, "deploy", StringComparison.Ordinal) ? "a deploy"
        : startedBy;

    /// <summary>
    /// The minutes an operator typed, a whole number from 1 to <see cref="MaxMinutes"/>, or the sentence that says what
    /// is wrong with it.
    /// </summary>
    internal static (int? Minutes, string? Problem) ParseMinutes(string text)
    {
        var trimmed = text.Trim();
        if (
            trimmed.Length == 0
            || !trimmed.All(char.IsAsciiDigit)
            || !int.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
        )
            return (null, "Give the drain's length as a whole number of minutes.");
        return n is < 1 or > MaxMinutes
            ? (null, $"A drain lasts from 1 to {MaxMinutes} minutes.")
            : (n, null);
    }

    private bool OnKey(Key key)
    {
        switch (Ui.Typed(key))
        {
            case "d":
                StartDrain();
                return true;
            case "u":
                Resume();
                return true;
            default:
                return VimKeys.Window(_context, key);
        }
    }

    private void StartDrain()
    {
        if (Drain is not { } drain)
            return;
        if (drain.Drained)
        {
            _context.Status("Already drained; u resumes.");
            return;
        }
        var values = _context.Prompts.Form(
            "Drain every host",
            [("Minutes", DefaultMinutes.ToString(CultureInfo.InvariantCulture))],
            accept: "Next"
        );
        if (values is not [var typed])
            return;
        var (minutes, problem) = ParseMinutes(typed);
        if (minutes is not { } length)
        {
            _context.Prompts.Tell("Drain", problem ?? "");
            return;
        }
        if (
            _context.Prompts.Ask(
                "Drain every host",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"For {length} minutes no host starts work from the queue, queues a scheduled run or picks up a "
                )
                    + "job. Work already running finishes. A schedule that comes due meanwhile is handled by its "
                    + "manifest's misfire policy once the drain ends.",
                "Drain"
            ) != 0
        )
            return;
        _context.Status("Drain: sending...");
        Ui.Start(
            _context.App,
            () =>
                _context.Client.DrainHostsAsync(
                    new DrainHostsVariables { Minutes = (int?)length },
                    _context.Closed
                ),
            answer =>
                Done(
                    "Drain",
                    answer.Data?.Operations?.Config.Drain is { } r ? (r.Success, r.Message) : null,
                    answer.Message,
                    "Drained."
                ),
            message => _context.Status(message),
            _context.Closed
        );
    }

    private void Resume()
    {
        if (Drain is not { } drain)
            return;
        if (!drain.Drained)
        {
            _context.Status("Not drained; d drains.");
            return;
        }
        if (
            _context.Prompts.Ask(
                "Resume every host",
                "Every host starts taking work again within a few seconds, whoever set the drain.",
                "Resume"
            ) != 0
        )
            return;
        _context.Status("Resume: sending...");
        Ui.Start(
            _context.App,
            () => _context.Client.ResumeHostsAsync(_context.Closed),
            answer =>
                Done(
                    "Resume",
                    answer.Data?.Operations?.Config.Resume is { } r ? (r.Success, r.Message) : null,
                    answer.Message,
                    "Resumed."
                ),
            message => _context.Status(message),
            _context.Closed
        );
    }

    private void Done(
        string action,
        (bool Success, string? Message)? result,
        string? refusal,
        string done
    )
    {
        _context.Status(
            result is not { } r ? $"{action} refused: {refusal ?? "no answer"}"
            : r.Success ? $"{action}: {r.Message ?? done}"
            : $"{action} refused: {r.Message ?? "Nothing changed."}"
        );
        Refresh();
    }
}
