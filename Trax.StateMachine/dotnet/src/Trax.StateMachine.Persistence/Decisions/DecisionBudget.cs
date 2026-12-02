using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Trax.Effect.Data.Services.DataContext;
using Trax.Effect.Data.Services.SqlDialect;
using Trax.Effect.Enums;
using Trax.Effect.Models;
using Trax.StateMachine.Features;

namespace Trax.StateMachine.Persistence.Decisions;

/// <summary>
/// Holds an owner to the decisions <see cref="DecisionBudgetOptions"/> allows them in a window. Called by the
/// <see cref="InvokeOutbox"/> in the transaction of every write that enters a deciding state, before anything is
/// written, so a refused write leaves the instance where it was and asks nothing.
/// </summary>
/// <remarks>
/// The count is of the work queue entries <see cref="IDecideTrain"/> was queued under for the owner since the window
/// began: a user's by the starter hash the entry records, which outlives the instance, and the system-owned instances'
/// all together. A decider's retry runs again under the same entry, so it is not counted again. An entry cancelled
/// before it was dispatched still counts: the owner set it off, and counting it keeps a send and a cancel in a loop
/// from going unbudgeted. The count is taken under a
/// transaction-scoped lock on the owner on Postgres, so concurrent entries by one owner, on any hosts, are counted one
/// after the other and cannot pass the budget together; SQLite serializes writing transactions already.
/// </remarks>
internal static class DecisionBudget
{
    /// <summary>
    /// Why <paramref name="owner"/> may not enter <paramref name="entered"/>'s state, which <paramref name="entering"/>
    /// runs, or null when it may: the state does not decide, or the owner's count is below the decision's budget.
    /// </summary>
    internal static async Task<InvokeWrite.Refused?> Refusal(
        IServiceProvider services,
        IDataContext context,
        DraftOwner owner,
        Snapshot entered,
        EnteringInvoke entering,
        CancellationToken cancellationToken
    )
    {
        if (entering.Spawn is not null || entering.TrainType != typeof(IDecideTrain))
            return null;

        // Only a decision the host file declares runs this train; a state that runs it with none is refused rather
        // than asked with no budget.
        if (
            services.GetService<DecisionCatalog>()?.At(entered.Machine, entered.State)
            is not { } decision
        )
            return Unasked(
                RefusalCode.InternalError,
                $"'{entered.Machine}' entered {entered.State}, which runs the train that asks a decision, but the "
                    + "host file declares no decision there."
            );

        var system = owner.Kind == SnapshotOwnerKind.System;
        var starter = system ? null : StarterOf(owner);
        if (!system && starter is null)
            return Unasked(
                InvokeOutbox.Forbidden,
                "A user-owned instance with no user key entered a state that decides, so its decisions cannot be "
                    + "counted against the budget."
            );

        var options = services.GetService<DecisionBudgetOptions>() ?? new DecisionBudgetOptions();
        var budget = options.For(decision.Name, system);
        await Lock(services, context, starter, cancellationToken).ConfigureAwait(false);
        var since =
            services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime - options.Window;
        var asked = await Asked(context, starter, since)
            .CountAsync(cancellationToken)
            .ConfigureAwait(false);
        if (asked < budget)
            return null;

        return new InvokeWrite.Refused(
            InvokeOutbox.LimitReached,
            options.RefusalMessage,
            system
                ? new InvalidOperationException(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"The decision '{decision.Name}' of '{entered.Machine}' was not asked: the system-owned "
                            + $"instances set off {asked} decisions in the last {options.Window}, and its budget is "
                            + $"{budget}."
                    )
                )
                : null
        );
    }

    // The starter hash a user owner's decisions are recorded under, or null when their key names nobody.
    private static string? StarterOf(DraftOwner owner) =>
        owner.UserKey is { } userKey ? RunStarter.OfUserKey(userKey) : null;

    // Orders the counts of one owner's concurrent entries, on any hosts: a transaction-scoped lock on Postgres. SQLite
    // serializes writing transactions already, and a provider without a dialect has nothing to lock.
    private static async Task Lock(
        IServiceProvider services,
        IDataContext context,
        string? starter,
        CancellationToken cancellationToken
    )
    {
        if (services.GetService<ISqlDialect>() is { } dialect && context is DbContext db)
            await db
                .Database.ExecuteSqlRawAsync(
                    dialect.LockSubject(),
                    [$"trax:decision-budget:{starter ?? "system"}"],
                    cancellationToken
                )
                .ConfigureAwait(false);
    }

    private static InvokeWrite.Refused Unasked(RefusalCode code, string why) =>
        new(code, "The step's work could not be started.", new InvalidOperationException(why));

    /// <summary>
    /// The decisions queued since <paramref name="since"/> by the user whose starter hash is <paramref name="starter"/>,
    /// or by every system-owned instance when it is null. Shaped to match the index
    /// <c>ix_work_queue_invoked_train_starter</c>.
    /// </summary>
    internal static IQueryable<Trax.Effect.Models.WorkQueue.WorkQueue> Asked(
        IDataContext context,
        string? starter,
        DateTime since
    ) =>
        starter is null
            ? context.WorkQueues.Where(w =>
                w.InvokingMachine != null
                && w.TrainName == DeclaredDecision.Train
                && w.StarterHash == null
                && w.InvokingOwnerKind == SnapshotOwnerKind.System
                && w.CreatedAt >= since
            )
            : context.WorkQueues.Where(w =>
                w.InvokingMachine != null
                && w.TrainName == DeclaredDecision.Train
                && w.StarterHash == starter
                && w.CreatedAt >= since
            );
}
