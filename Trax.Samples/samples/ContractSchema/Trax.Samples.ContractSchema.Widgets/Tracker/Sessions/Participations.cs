using System.Text.Json.Nodes;
using Trax.Api.Auth;
using Trax.Core.Exceptions;
using Trax.Core.Extensions;
using Trax.StateMachine;
using Trax.StateMachine.Persistence;

namespace Trax.Samples.ContractSchema.Widgets.Tracker.Sessions;

/// <summary>
/// The caller's participation in a session: read, joined, and what they may do next. Each caller
/// has their own instance per session, so one caller never reads or moves another's.
/// </summary>
public sealed class Participations(
    ISnapshotMachineRegistry registry,
    IEnumerable<IMachine> machines,
    IMachineAvailableEvents available,
    ISnapshotPrincipal principal,
    TraxCaller who,
    ICallerAuthorization? caller,
    SessionBoard board
)
{
    private ISnapshotDraftService Drafts =>
        registry.Service(ParticipationMachine.MachineName)
        ?? throw new InvalidOperationException("The participation machine is not registered.");

    private string UserKey =>
        principal.CurrentUserKey
        ?? throw new UnauthorizedAccessException("Sign in to take part in a session.");

    /// <summary>The session as the caller sees it, or null when there is no session by that id.</summary>
    public async Task<SessionAnswer?> ReadAsync(string session, CancellationToken ct)
    {
        if (board.NameOf(session) is not { } name)
            return null;
        var actor = ActorOf(UserKey);
        var snapshot = await LoadAsync(actor, session, ct).ConfigureAwait(false);
        var state = snapshot?.State ?? nameof(ParticipationState.Listed);
        var events = await available
            .Of(Machine, state, snapshot?.Context ?? new JsonObject(), actor, ct)
            .ConfigureAwait(false);
        return new SessionAnswer(
            session,
            name,
            state.ToUpperInvariant(),
            board.PeopleIn(session),
            [.. events.Select(e => Enum.Parse<SessionAction>(e, ignoreCase: true))]
        );
    }

    /// <summary>Whether the caller has joined the session and not left it.</summary>
    public async Task<bool> HasJoinedAsync(string session, CancellationToken ct) =>
        (await LoadAsync(ActorOf(UserKey), session, ct).ConfigureAwait(false))?.State
            is nameof(ParticipationState.Joined);

    /// <summary>Joins the caller to the session, through the machine, which refuses a join it does not allow.</summary>
    public async Task JoinAsync(string session, CancellationToken ct)
    {
        if (board.NameOf(session) is null)
            // A TrainException's own message is the one a caller is shown.
            throw new TrainException("There is no session by that id.");
        var userKey = UserKey;
        var actor = ActorOf(userKey);
        var id = IdOf(session, userKey);
        if (await LoadAsync(actor, session, ct).ConfigureAwait(false) is null)
        {
            var fresh = new Snapshot
            {
                Machine = ParticipationMachine.MachineName,
                Version = 1,
                State = nameof(ParticipationState.Listed),
                Context = new JsonObject(),
            };
            await Drafts.Autosave(userKey, id, Drafts.Serialize(fresh), ct).ConfigureAwait(false);
        }
        var outcome = await Drafts
            .Advance(actor, id, nameof(ParticipationTrigger.Join), cancellationToken: ct)
            .ConfigureAwait(false);
        if (outcome is not AdvanceOutcome.Advanced)
            throw new InvalidOperationException(
                "The session did not take the join: " + outcome + "."
            );
        board.Joined(session, who.Principal?.DisplayName ?? userKey);
    }

    private IMachine Machine => machines.OfType<ParticipationMachine>().FirstOrDefault().NotNull();

    private async Task<Snapshot?> LoadAsync(
        Actor.Client actor,
        string session,
        CancellationToken ct
    ) =>
        await Drafts.Load(actor, IdOf(session, actor.UserKey), ct).ConfigureAwait(false)
            is LoadResult.Loaded loaded
            ? loaded.Snapshot
            : null;

    /// <summary>The caller, as the machine's rules judge them: by their roles and the host's policies.</summary>
    private Actor.Client ActorOf(string userKey) =>
        caller is null
            ? new Actor.Client(userKey)
            : new Actor.Client(userKey, caller.IsInRole, caller.SatisfiesPolicy);

    private static Guid IdOf(string session, string userKey) =>
        MachineInstanceId.For(ParticipationMachine.MachineName, MachineKey.Of(session, userKey));
}
