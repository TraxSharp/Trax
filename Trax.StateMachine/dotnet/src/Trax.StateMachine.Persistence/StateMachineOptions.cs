using System.Reflection;
using Microsoft.Extensions.DependencyInjection;

namespace Trax.StateMachine.Persistence;

/// <summary>
/// Host-level options for the state-machine subsystem, configured through the
/// <see cref="StateMachinesBuilderExtensions.AddStateMachines(Trax.Effect.Configuration.TraxBuilder.TraxBuilderWithEffects, System.Action{StateMachineOptions}, System.Reflection.Assembly[])"/>
/// overload and read by the machine registry when it builds a per-machine draft service.
/// </summary>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/statemachine-api/add-state-machines#options">SDK reference</seealso>
public sealed class StateMachineOptions
{
    /// <summary>The draft TTL a host has unless it sets <see cref="DraftTtl"/>: 30 days.</summary>
    public static readonly TimeSpan DefaultDraftTtl = TimeSpan.FromDays(30);

    /// <summary>The longest a user's draft lives unless the host sets <see cref="MaxDraftLifetime"/>: 90 days.</summary>
    public static readonly TimeSpan DefaultMaxDraftLifetime = TimeSpan.FromDays(90);

    /// <summary>The most drafts one user may hold unless the host sets <see cref="MaxDraftsPerUser"/>: 50.</summary>
    public const int DefaultMaxDraftsPerUser = 50;

    /// <summary>
    /// How long a user's draft survives without activity (a sliding window on the row's last update). Drafts
    /// expire after it by default: a background sweep on every host that registers machines deletes a user's draft
    /// idle past it, cancelling nothing and leaving alone a draft whose state is waiting on an invoked run or whose
    /// timer is still pending (up to <see cref="MaxDraftLifetime"/>), and a draft an effect is running on, and never
    /// touching a system-owned instance. It keeps an instance in a state only the server puts it in (a committed
    /// state, an effect's target, an invoked train's outcome target, a gated event's target), however long it is
    /// idle, as <see cref="MaxDraftLifetime"/> does: that is the record of what the server did. Its delete is conditional on the revision it read, so a draft written since
    /// is kept. A read never deletes. Defaults to <see cref="DefaultDraftTtl"/>; must be positive, and a host that sets
    /// it longer than <see cref="MaxDraftLifetime"/> refuses to start (a lifetime set below the default TTL is a hard
    /// cap and is accepted). <see langword="null"/>
    /// turns idle expiry off; <see cref="MaxDraftLifetime"/> still applies, so set that to <see langword="null"/> as well for a
    /// draft to live until it is discarded.
    /// </summary>
    public TimeSpan? DraftTtl
    {
        get;
        set
        {
            if (value is { } ttl)
                ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(
                    ttl,
                    TimeSpan.Zero,
                    nameof(value)
                );
            field = value;
            DraftTtlSet = true;
        }
    } = DefaultDraftTtl;

    /// <summary>Whether the host set <see cref="DraftTtl"/> itself rather than keeping the default.</summary>
    internal bool DraftTtlSet { get; private set; }

    /// <summary>
    /// The most drafts one user may hold, counted across every machine. A <c>start</c>, or a save that creates a new
    /// draft, past it is refused with <c>TOO_MANY_DRAFTS</c> and writes nothing; a retried start returns the instance
    /// it created, a save over a draft the user holds is not a new one, a draft idle past <see cref="DraftTtl"/> no
    /// longer counts, and system-owned instances never count. The count and the insert are one transaction, under a
    /// lock on the user, so concurrent starts cannot pass it together. Defaults to
    /// <see cref="DefaultMaxDraftsPerUser"/>; must be positive. <see langword="null"/> sets no cap. The InMemory provider has no
    /// transactions to hold the cap in: it does not apply the default, and a host that sets a cap on it refuses to
    /// start.
    /// </summary>
    public int? MaxDraftsPerUser
    {
        get;
        set
        {
            if (value is { } cap)
                ArgumentOutOfRangeException.ThrowIfLessThan(cap, 1, nameof(value));
            field = value;
            MaxDraftsPerUserSet = true;
        }
    } = DefaultMaxDraftsPerUser;

    /// <summary>Whether the host set <see cref="MaxDraftsPerUser"/> itself rather than keeping the default.</summary>
    internal bool MaxDraftsPerUserSet { get; private set; }

    /// <summary>Whether the provider cannot hold a cap (InMemory), so none is applied.</summary>
    internal bool CapUnavailable { get; set; }

    /// <summary>The cap a host applies: <see cref="MaxDraftsPerUser"/>, unless the provider cannot hold one.</summary>
    internal int? EffectiveMaxDraftsPerUser => CapUnavailable ? null : MaxDraftsPerUser;

    /// <summary>How often the draft sweep runs on a host that registers machines.</summary>
    internal TimeSpan DraftSweepInterval { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// How often this host's outcome reconciler sweeps for invoked runs that have ended and applies each one's
    /// outcome to the state that invoked it. The default is 5 seconds. The sweep is the guarantee, not the usual
    /// path: the host that ran the train applies the outcome as soon as it is recorded, and on Postgres a
    /// notification wakes every host's reconciler sooner. It decides how long an outcome waits when both of those
    /// miss it (a crash after the run, a run the reaper failed, a cancel before dispatch), and how often the
    /// sweep runs while the notifications are not being heard. Must be positive.
    /// </summary>
    public TimeSpan InvokeOutcomeSweepInterval
    {
        get;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero);
            field = value;
        }
    } = TimeSpan.FromSeconds(5);

    /// <summary>The shortest <see cref="ChangeFeedPollInterval"/> a host may set.</summary>
    public static readonly TimeSpan MinimumChangeFeedPollInterval = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// How often the change feed polls for writes where it cannot be told of them: on SQLite and InMemory, and on
    /// Postgres with <see cref="StateMachineChangeFeed.Poll"/>. A write committed in this host reaches its watchers at
    /// once whatever this is; the poll finds the writes other hosts make. The default is 1 second; it may not be
    /// shorter than <see cref="MinimumChangeFeedPollInterval"/>.
    /// </summary>
    public TimeSpan ChangeFeedPollInterval
    {
        get;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, MinimumChangeFeedPollInterval);
            field = value;
        }
    } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How often this host's outcome reconciler sweeps while it hears the provider's notification of invoked runs
    /// ending (Postgres): each notification delivers its run at once, and the reconciler sweeps in full whenever it
    /// subscribes again after losing them, so the sweep only has to catch what both miss. The default is 1 minute.
    /// Never shorter than <see cref="InvokeOutcomeSweepInterval"/>, which applies whenever the notifications are not
    /// heard. Must be positive.
    /// </summary>
    public TimeSpan InvokeOutcomeSweepIntervalWhileListening
    {
        get;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero);
            field = value;
        }
    } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// The longest a user's draft may live, counted from its creation, however its timers or its activity extend it.
    /// A draft idle past <see cref="DraftTtl"/> is kept while a timer of its state is still pending, so the state can
    /// move on by itself; this bounds that. The draft sweep deletes a user's draft created longer ago than this,
    /// whether or not it is idle or has a timer pending; one whose state waits on an invoked run has the run cancelled
    /// first. It keeps an instance in a state only the server puts it in (a committed state, an effect's target, an
    /// invoked train's outcome target, a gated event's target): that is the record of what the server did, and how
    /// long it stays is the host's to decide. It skips a draft an effect is running on until the effect settles. A
    /// write that moves a draft back to its machine's initial state from another state starts a new logical draft, so
    /// its age counts from that write: an instance a page keeps per user and resets for each piece of work is not
    /// deleted while one is being written. A draft written before its creation time was recorded counts its age from
    /// its last write. Defaults to
    /// <see cref="DefaultMaxDraftLifetime"/>; must be positive. A host that sets <see cref="DraftTtl"/> longer than
    /// this refuses to start, rather than the TTL raising it; set below the default TTL alone, it caps every draft.
    /// <see langword="null"/> sets no bound.
    /// </summary>
    public TimeSpan? MaxDraftLifetime
    {
        get;
        set
        {
            if (value is { } lifetime)
                ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(
                    lifetime,
                    TimeSpan.Zero,
                    nameof(value)
                );
            field = value;
        }
    } = DefaultMaxDraftLifetime;

    /// <summary>
    /// Whether <paramref name="machine"/> is served to clients through its own typed operations: its own type carries
    /// <see cref="Trax.Effect.Attributes.TraxMachineAttribute"/>, however the machine was registered. The attribute is
    /// not inherited, so a subclass of a served machine is not served by its base being so.
    /// </summary>
    internal static bool IsServed(IMachine machine) => IsMarked(machine.GetType());

    /// <summary>Whether <paramref name="machine"/> itself carries <see cref="Trax.Effect.Attributes.TraxMachineAttribute"/>.</summary>
    internal static bool IsMarked(Type machine) =>
        machine.IsDefined(typeof(Trax.Effect.Attributes.TraxMachineAttribute), inherit: false);

    /// <summary>
    /// The machines of <paramref name="machines"/> served to clients, those marked
    /// <see cref="Trax.Effect.Attributes.TraxMachineAttribute"/>, ordered by type full name, each type once: a machine
    /// registered twice is served once.
    /// </summary>
    internal static IReadOnlyList<IMachine> Served(IEnumerable<IMachine> machines) =>
        RegisteredMachines
            .Distinct(machines)
            .Where(IsServed)
            .OrderBy(m => m.GetType().FullName, StringComparer.Ordinal)
            .ToList();

    /// <summary>
    /// The served machine types <paramref name="services"/> shows before the container is built: each
    /// <see cref="IMachine"/> registered by its type, or as an instance, whose type is marked. A machine registered
    /// through a factory is known only once the container builds it.
    /// </summary>
    internal static IReadOnlyList<Type> ServedIn(IServiceCollection services) =>
        services
            .Where(d => d.ServiceType == typeof(IMachine) && !d.IsKeyedService)
            .Select(d => d.ImplementationType ?? d.ImplementationInstance?.GetType())
            .OfType<Type>()
            .Where(IsMarked)
            .Distinct()
            .ToList();

    /// <summary>
    /// Serve the six generic <c>stateMachine</c> mutations (<c>startSnapshot</c>, <c>saveSnapshot</c>,
    /// <c>advanceSnapshot</c>, <c>loadSnapshot</c>, <c>sendSnapshot</c>, <c>discardSnapshot</c>) in GraphQL, each behind
    /// the authorization policy the options name.
    /// Without this call the trains behind them are still registered, so the mediator dispatches them for host code
    /// and a machine's own surface, but no client reaches them. While the opt-in is on, every user-owned machine is
    /// reachable through them, so each must declare a rule for every event, its start and its reads, under the same
    /// startup check as an exposed machine. Calling it without a
    /// <see cref="GenericStateMachineMutationOptions.Policy"/> refuses to start.
    /// </summary>
    /// <param name="configure">Sets the policy that gates the generic mutations.</param>
    /// <exception cref="ArgumentNullException"><paramref name="configure"/> is null.</exception>
    public StateMachineOptions ExposeGenericStateMachineMutations(
        Action<GenericStateMachineMutationOptions> configure
    )
    {
        ArgumentNullException.ThrowIfNull(configure);
        var options = new GenericStateMachineMutationOptions();
        configure(options);
        GenericMutationsExposed = true;
        GenericMutationsPolicy = options.Policy;
        return this;
    }

    /// <summary>
    /// Serve the machines <c>trax machine from-gherkin</c> wrote to <paramref name="directory"/> (ADR
    /// <c>Trax.Docs/adr/0058</c>): each <c>&lt;machine&gt;.ir.json</c> with the access, policies, views and system
    /// instances its <c>host.json</c> gives. A relative path is read from the application's base directory, where a
    /// build copies content. The directory is read and checked when <c>AddStateMachines</c> runs, so a host whose files
    /// disagree, or whose IR the host file was not derived from, refuses to start.
    /// </summary>
    /// <param name="directory">The directory <c>from-gherkin</c> writes.</param>
    /// <param name="trainAssemblies">Where the trains the machines invoke are found, by their full name.</param>
    /// <exception cref="ArgumentException"><paramref name="directory"/> is empty.</exception>
    /// <exception cref="InvalidOperationException">It was called twice.</exception>
    public StateMachineOptions ServeFeatures(string directory, params Assembly[] trainAssemblies)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(trainAssemblies);
        if (FeaturesDirectory is not null)
            throw new InvalidOperationException(
                "ServeFeatures was called twice. A host serves one directory, which from-gherkin writes whole."
            );
        FeaturesDirectory = Path.IsPathRooted(directory)
            ? directory
            : Path.Combine(AppContext.BaseDirectory, directory);
        FeatureTrainAssemblies = trainAssemblies;
        return this;
    }

    /// <summary>
    /// Configure the runner that fires the policies of the machines <see cref="ServeFeatures"/> serves: how many owed
    /// firings one pass takes, how many instances one broadcast reaches, and how long it waits when nothing is owed.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="configure"/> is null.</exception>
    public StateMachineOptions PolicyRunner(Action<PolicyRunnerOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        ConfigurePolicyRunner = configure;
        return this;
    }

    /// <summary>
    /// Register the lookup <paramref name="name"/> as a typed delegate, for every machine that declares it with
    /// <c>LookupFrom</c> or a lexicon's <c>Lookup: name from field</c>. Its first parameters are the lookup's, in the
    /// order the machine names the fields, each parsed from the field's JSON into the parameter's type (a
    /// <see cref="Guid"/>, a number, a string, a date); after them, a <see cref="CancellationToken"/>, a
    /// <see cref="MachineLookupOwner"/>, or any service, resolved in a scope of the lookup's own. It returns the value,
    /// or a task of it: a <see cref="DateTimeOffset"/> or <see cref="DateTime"/> is written as an instant in UTC, null
    /// as a missing value, so a rule reads it as absent. A field that is null or does not parse runs no lookup, and
    /// every rule that reads it fails.
    /// </summary>
    /// <param name="name">The lookup's name, as the machine names it.</param>
    /// <param name="look">The delegate: <c>async (Guid orderId, IOrders orders, CancellationToken ct) =&gt; ...</c>.</param>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty, or registered already.</exception>
    public StateMachineOptions Lookup(string name, Delegate look)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(look);
        if (!LookupDelegates.TryAdd(name, look))
            throw new ArgumentException(
                $"The lookup '{name}' is registered already; a lookup has one delegate.",
                nameof(name)
            );
        return this;
    }

    /// <summary>The delegate lookups <see cref="Lookup"/> registered, by name.</summary>
    internal Dictionary<string, Delegate> LookupDelegates { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Configure how many decisions one owner may set off in a window, for the machines <see cref="ServeFeatures"/>
    /// serves whose states decide: a budget for every user, one shared by the system-owned instances, a budget of its
    /// own for a decision, and what a refused client is told. A host that never calls it has the defaults of
    /// <see cref="DecisionBudgetOptions"/>, never no budget.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="configure"/> is null.</exception>
    public StateMachineOptions DecisionBudget(Action<DecisionBudgetOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        ConfigureDecisionBudget = configure;
        return this;
    }

    /// <summary>The most instances of one machine a view returns unless the host sets <see cref="ViewRowLimit"/>: 100.</summary>
    public const int DefaultViewRowLimit = 100;

    /// <summary>
    /// The most instances of each user machine one read of a view returns (the views <see cref="ServeFeatures"/>
    /// serves): the caller's newest, by when each was created, listed oldest first. An instance older than those is
    /// not in the view; the machine's own <c>get</c> still reads it. Defaults to <see cref="DefaultViewRowLimit"/>; must
    /// be positive. A system machine's instance is one row and is not counted.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value set is less than 1.</exception>
    public int ViewRowLimit
    {
        get;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            field = value;
        }
    } = DefaultViewRowLimit;

    /// <summary>The directory <see cref="ServeFeatures"/> named, as a full path, or null.</summary>
    internal string? FeaturesDirectory { get; private set; }

    internal Assembly[] FeatureTrainAssemblies { get; private set; } = [];

    internal Action<PolicyRunnerOptions>? ConfigurePolicyRunner { get; private set; }

    internal Action<DecisionBudgetOptions>? ConfigureDecisionBudget { get; private set; }

    /// <summary>Whether <see cref="ExposeGenericStateMachineMutations"/> opted in to the generic mutations.</summary>
    internal bool GenericMutationsExposed { get; private set; }

    /// <summary>
    /// The policy <see cref="ExposeGenericStateMachineMutations"/> gates the generic mutations with, or <see langword="null"/>
    /// when it named none or was not called.
    /// </summary>
    internal string? GenericMutationsPolicy { get; private set; }

    /// <summary>
    /// How this host hears that an instance changed, to push it to the clients watching it (the push (<c>&lt;machine&gt;Changed</c>),
    /// the operator feed). Defaults to <see cref="StateMachineChangeFeed.Notify"/>. It matters on Postgres only:
    /// SQLite and InMemory have no notifications and always poll.
    /// </summary>
    /// <remarks>
    /// <para><see cref="StateMachineChangeFeed.Notify"/> hears the database's notice of every committed write at once.
    /// Its cost is on the writes: every transaction that sends a Postgres <c>NOTIFY</c> takes one lock shared by the
    /// whole cluster and holds it through its commit, so concurrent writes to instances commit one at a time, together
    /// with every other notifying transaction (the work queue's and invoked runs' notices among them).</para>
    /// <para><see cref="StateMachineChangeFeed.Poll"/> opens no listening session and reads the watched rows' revisions
    /// once a second while something watches, as SQLite does: a change reaches a watcher up to a second later, and
    /// every host with an open watch reads those rows each second (an operator feed on one machine reads that machine's
    /// rows, one on every machine the whole table). It takes the snapshot notice off the writes only once the database
    /// stops sending it, and only database-wide: <c>ALTER DATABASE &lt;name&gt; SET trax.snapshot_notify = 'off'</c>
    /// (<c>'off'</c> in any case turns them off; write <c>'on'</c> or <c>'off'</c>, since any other value keeps them
    /// on). A write in the same transaction as another notice (a work queue entry, an invoked run) still takes the
    /// notify lock for that one. A host in this mode whose database still notifies starts, and logs a warning: polling
    /// is correct either way, and a fleet moving to it deploys every host first and turns the notices off after, so no
    /// host listening for them is left unnotified.</para>
    /// <para>The trigger reads the setting in the session that writes, so a role setting
    /// (<c>ALTER ROLE ... SET</c>), a connection string's <c>Options=-c trax.snapshot_notify=off</c> or a
    /// <c>SET LOCAL</c> turns the notices off for some writers only, and a host on
    /// <see cref="StateMachineChangeFeed.Notify"/> never hears their writes. None of them is supported while any host
    /// listens.</para>
    /// <para>A host left on <see cref="StateMachineChangeFeed.Notify"/> refuses to start when it can tell that some
    /// write sends no notice: the database's own setting is off, a role's is, its own session's is, or the trigger is
    /// not enabled for ordinary sessions (<c>tgenabled</c> other than <c>O</c> or <c>A</c>). It reads the database's
    /// setting from the catalog, not from its own session, and warns when its session reads otherwise. Another host's
    /// connection string or <c>SET LOCAL</c> is invisible to it. The check is made at startup: turning the notices off
    /// while such a host runs leaves its watchers silent until it restarts.</para>
    /// </remarks>
    public StateMachineChangeFeed ChangeFeed
    {
        get;
        set
        {
            if (!Enum.IsDefined(value))
                throw new ArgumentOutOfRangeException(
                    nameof(value),
                    value,
                    $"{nameof(ChangeFeed)} is {nameof(StateMachineChangeFeed.Notify)} or {nameof(StateMachineChangeFeed.Poll)}."
                );
            field = value;
        }
    } = StateMachineChangeFeed.Notify;
}
