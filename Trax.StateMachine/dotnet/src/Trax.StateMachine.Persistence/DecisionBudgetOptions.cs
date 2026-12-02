namespace Trax.StateMachine.Persistence;

/// <summary>
/// How many decisions one owner may set off in a window, for the machines served from features whose states decide.
/// Each decision is a paid call to a model, and the cap on live runs bounds only how many run at once, not how many
/// are asked: an owner who starts and sends in a loop would otherwise buy as many as they can send. Set it with
/// <see cref="StateMachineOptions.DecisionBudget"/>.
/// </summary>
/// <remarks>
/// <para>
/// The budget is checked when a write would enter a deciding state, in the transaction that enters it, counting the
/// decisions the owner set off since <see cref="Window"/> ago, whichever decision and machine they were. When the count
/// has reached the budget of the decision about to be asked, the write is refused with <see cref="RefusalMessage"/>:
/// the instance stays where it was and nothing is asked. A decision with no budget of its own
/// (<see cref="Decision"/>) has <see cref="PerOwner"/>, or <see cref="SystemOwned"/> on a system-owned instance.
/// </para>
/// <para>
/// A user is counted by their own decisions. Every system-owned instance shares one count, host-wide: a policy, a
/// timer or an outcome that would enter a deciding state past it is refused, logged and not tried again.
/// </para>
/// </remarks>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/statemachine-api/decide-train#budget">SDK reference</seealso>
public sealed class DecisionBudgetOptions
{
    /// <summary>The decisions one user may set off in a window unless the host sets <see cref="PerOwner"/>: 60.</summary>
    public const int DefaultPerOwner = 60;

    /// <summary>
    /// The decisions every system-owned instance together may set off in a window unless the host sets
    /// <see cref="SystemOwned"/>: 600.
    /// </summary>
    public const int DefaultSystemOwned = 600;

    /// <summary>The window decisions are counted over unless the host sets <see cref="Window"/>: one minute.</summary>
    public static readonly TimeSpan DefaultWindow = TimeSpan.FromMinutes(1);

    /// <summary>The longest window: one hour.</summary>
    public static readonly TimeSpan MaxWindow = TimeSpan.FromHours(1);

    /// <summary>What a refused client is told unless the host sets <see cref="RefusalMessage"/>.</summary>
    public const string DefaultRefusalMessage =
        "Too many requests like this one in a short time. Wait a little, then try again.";

    private readonly Dictionary<string, (int PerOwner, int? SystemOwned)> _decisions = new(
        StringComparer.Ordinal
    );

    /// <summary>
    /// The decisions one user may set off in <see cref="Window"/>, across every machine they own. Defaults to
    /// <see cref="DefaultPerOwner"/>. Zero refuses every decision.
    /// </summary>
    public int PerOwner { get; set; } = DefaultPerOwner;

    /// <summary>
    /// The decisions every system-owned instance together may set off in <see cref="Window"/>. Defaults to
    /// <see cref="DefaultSystemOwned"/>. Zero refuses every decision a system-owned instance would make.
    /// </summary>
    public int SystemOwned { get; set; } = DefaultSystemOwned;

    /// <summary>
    /// How far back decisions are counted, a sliding window ending at the write. Defaults to <see cref="DefaultWindow"/>;
    /// more than zero and at most <see cref="MaxWindow"/>.
    /// </summary>
    public TimeSpan Window { get; set; } = DefaultWindow;

    /// <summary>
    /// What the client whose send is refused is told. Defaults to <see cref="DefaultRefusalMessage"/>. It is shown as
    /// written, so it names nothing the client should not see.
    /// </summary>
    public string RefusalMessage { get; set; } = DefaultRefusalMessage;

    /// <summary>
    /// Gives the decision <paramref name="name"/> a budget of its own: it is asked only while the owner's count of
    /// every decision in the window is below <paramref name="perOwner"/> (or below <paramref name="systemOwned"/> on a
    /// system-owned instance, which keeps <see cref="SystemOwned"/> when null). A lower budget keeps a costly decision
    /// rarer than the rest; a higher one lets a cheap one go on after the others are refused.
    /// </summary>
    /// <param name="name">The decision's name, as the lexicon declares it.</param>
    /// <param name="perOwner">The owner's budget for this decision.</param>
    /// <param name="systemOwned">The system-owned instances' budget for this decision, or null for <see cref="SystemOwned"/>.</param>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A budget is negative.</exception>
    /// <exception cref="InvalidOperationException">The decision was given a budget already.</exception>
    public DecisionBudgetOptions Decision(string name, int perOwner, int? systemOwned = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfNegative(perOwner);
        if (systemOwned is { } system)
            ArgumentOutOfRangeException.ThrowIfNegative(system, nameof(systemOwned));
        if (!_decisions.TryAdd(name, (perOwner, systemOwned)))
            throw new InvalidOperationException(
                $"The decision '{name}' was given a budget twice. Give each decision one."
            );
        return this;
    }

    /// <summary>The decisions given a budget of their own.</summary>
    internal IEnumerable<string> Named => _decisions.Keys;

    /// <summary>The budget of <paramref name="decision"/> for a user, or for the system-owned instances.</summary>
    internal int For(string decision, bool systemOwned) =>
        _decisions.TryGetValue(decision, out var own)
            ? systemOwned
                ? own.SystemOwned ?? SystemOwned
                : own.PerOwner
            : systemOwned
                ? SystemOwned
                : PerOwner;

    // Refuses a value the check cannot work with: a negative budget, a window that counts nothing or reaches past the
    // run history a host keeps, or a message that tells the client nothing.
    internal void Validate()
    {
        if (PerOwner < 0)
            throw OutOfRange(
                nameof(PerOwner),
                PerOwner,
                "DecisionBudgetOptions.PerOwner cannot be negative."
            );
        if (SystemOwned < 0)
            throw OutOfRange(
                nameof(SystemOwned),
                SystemOwned,
                "DecisionBudgetOptions.SystemOwned cannot be negative."
            );
        if (Window <= TimeSpan.Zero || Window > MaxWindow)
            throw OutOfRange(
                nameof(Window),
                Window,
                $"DecisionBudgetOptions.Window must be more than zero and at most {MaxWindow}."
            );
        if (string.IsNullOrWhiteSpace(RefusalMessage))
            throw Invalid(
                nameof(RefusalMessage),
                "DecisionBudgetOptions.RefusalMessage cannot be empty: it is what a refused client is told."
            );
    }

    // The option's own name is the parameter it names: the options are set by property, and checked together here.
    private static ArgumentOutOfRangeException OutOfRange(
        string option,
        object value,
        string message
    ) => new(option, value, message);

    private static ArgumentException Invalid(string option, string message) => new(message, option);
}
