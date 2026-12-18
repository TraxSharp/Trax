using System.Security.Claims;
using System.Text.Json.Nodes;
using HotChocolate;
using HotChocolate.Execution;
using HotChocolate.Language;
using HotChocolate.Resolvers;
using HotChocolate.Types;
using Microsoft.Extensions.DependencyInjection;
using Trax.Api.GraphQL.Authorization;
using Trax.Api.GraphQL.Subscriptions;
using Trax.Effect.Data.Services.DataContext;
using Trax.Effect.Enums;
using Trax.StateMachine;
using Trax.StateMachine.Features;
using Trax.StateMachine.Persistence;
using Trax.StateMachine.Persistence.FromIr;

namespace Trax.Api.GraphQL.TypeModules;

// Each view's push, subscription { <view>ViewChanged }: the view as its query answers it, at once and then again after
// every write that may change what it shows the caller. Read from the host's change hub, which re-reads each written
// row once however many watch it; the caller's own rules decide which writes count, and the view is read again through
// the same reader as the query, so a push never shows what the query would not.
internal sealed partial class MachineViewTypeModule
{
    /// <summary>The push field of the view whose query field is <paramref name="field"/>: <c>returnsViewChanged</c>.</summary>
    internal static string PushFieldOf(string field) => field + "ViewChanged";

    // Where a view's push takes its place under the push limits: one place per view, below every row id.
    private static long PushSlotOf(HostView view) =>
        -1 - (long)(uint)StringComparer.Ordinal.GetHashCode(view.Name);

    private static ObjectTypeExtension PushFields(
        List<(string Field, string Type, HostView View)> fields,
        IReadOnlyDictionary<string, IMachine> byName
    ) =>
        new(d =>
        {
            d.Name(MachineChangedSubscription.SubscriptionType);
            foreach (var (field, type, view) in fields)
                d.Field(PushFieldOf(field))
                    .Description(
                        $"The view '{view.Name}' for the caller, pushed: as it reads now, then again whenever a "
                            + "write changes what it shows the caller. A caller who is not one of its readers is "
                            + "refused FORBIDDEN."
                    )
                    .Type(new NonNullTypeNode(new NamedTypeNode(type)))
                    .Resolve(ctx => ctx.GetEventMessage<JsonObject>())
                    .Subscribe(ctx => SubscribeAsync(ctx, view, byName));
        });

    // Refuses a machine whose push lands on a view's: HotChocolate would refuse the schema in words naming neither.
    private static void CheckPushNames(
        IEnumerable<IMachine> machines,
        List<(string Field, string Type, HostView View)> fields
    )
    {
        foreach (var machine in machines)
        {
            var push = MachineChangedSubscription.FieldOf(machine.Name);
            foreach (var (field, _, view) in fields)
                if (string.Equals(push, PushFieldOf(field), StringComparison.Ordinal))
                    throw new InvalidOperationException(
                        $"The machine '{machine.Name}' and the view '{view.Name}' are both pushed as {push}: "
                            + "rename one."
                    );
        }
    }

    private static async ValueTask<ISourceStream> SubscribeAsync(
        IResolverContext ctx,
        HostView view,
        IReadOnlyDictionary<string, IMachine> byName
    )
    {
        var services = ctx.Services;
        var userKey = services.GetService<ISnapshotPrincipal>()?.CurrentUserKey;
        if (string.IsNullOrWhiteSpace(userKey))
            throw new GraphQLException(EndpointPolicyRequestMiddleware.NotAuthorized());
        var caller = CallerRules.Client(userKey, services.GetService<ICallerAuthorization>());
        if (!IsReader(view, caller))
            throw new GraphQLException(Forbidden());

        var lease =
            services.GetRequiredService<MachineWatchLimits>().TryAcquire(userKey, PushSlotOf(view))
            ?? throw new GraphQLException(
                ErrorBuilder
                    .New()
                    .SetMessage(
                        $"You may hold {MachineWatchLimits.PerInstance} subscriptions to one view. Complete "
                            + "one to open another."
                    )
                    .SetCode(RefusalCode.TooManySubscriptions.ToWire())
                    .Build()
            );
        SnapshotWatch watch;
        try
        {
            var machines = view
                .Reads.Select(r => r.Machine)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            watch = services
                .GetRequiredService<SnapshotWatchHub>()
                .WatchAll(machines.Count == 1 ? machines[0] : null);
        }
        catch
        {
            lease.Dispose();
            throw;
        }

        var concerns = await Concerns(view, caller, byName, ctx.RequestAborted)
            .ConfigureAwait(false);
        return new MachineViewChangedStream(
            watch,
            lease,
            Reader(services, view, caller, byName),
            concerns
        )
        {
            Recheck = SubscriptionRecheck.For(
                services,
                ctx.GetGlobalStateOrDefault<ClaimsPrincipal>("ClaimsPrincipal"),
                _ => ValueTask.FromResult(IsReader(view, caller))
            ),
        };
    }

    // Reads the view for the caller in a scope of its own, as the query does, recording a row of another owner's
    // instance the first time this push shows it.
    private static Func<CancellationToken, Task<JsonObject>> Reader(
        IServiceProvider services,
        HostView view,
        Actor.Client caller,
        IReadOnlyDictionary<string, IMachine> byName
    )
    {
        var scopes = services.GetRequiredService<IServiceScopeFactory>();
        var recorded = new HashSet<long>();
        return async ct =>
        {
            var scope = scopes.CreateAsyncScope();
            await using (scope.ConfigureAwait(false))
            {
                var scoped = scope.ServiceProvider;
                return await MachineViewReader
                    .Read(
                        scoped.GetRequiredService<IDataContext>(),
                        view,
                        caller,
                        byName,
                        scoped.GetService<StateMachineOptions>()?.ViewRowLimit
                            ?? StateMachineOptions.DefaultViewRowLimit,
                        scoped.GetService<TimeProvider>() ?? TimeProvider.System,
                        ct,
                        recorded
                    )
                    .ConfigureAwait(false);
            }
        };
    }

    // Which writes may change what the view shows the caller: any to a system instance it reads, the caller's own, and
    // every owner's of a machine the caller reads across owners. A change that may have been missed, or a delete the hub
    // cannot place, counts.
    private static async Task<Func<SnapshotRowChange, bool>> Concerns(
        HostView view,
        Actor.Client caller,
        IReadOnlyDictionary<string, IMachine> byName,
        CancellationToken ct
    )
    {
        var reads = view.Reads.Select(r => r.Machine).ToHashSet(StringComparer.Ordinal);
        var across = new HashSet<string>(StringComparer.Ordinal);
        foreach (var machine in reads)
            if (
                byName.GetValueOrDefault(machine) is IMachineInternals internals
                && await CallerRules.ReadsAcross(caller, internals.Rules, ct).ConfigureAwait(false)
            )
                across.Add(machine);
        return change =>
            change.Kind is SnapshotRowChangeKind.Reload
            || change.Machine is null
            || (
                reads.Contains(change.Machine)
                && (
                    change.OwnerKind is SnapshotOwnerKind.System
                    || string.Equals(change.UserKey, caller.UserKey, StringComparison.Ordinal)
                    || across.Contains(change.Machine)
                )
            );
    }
}
