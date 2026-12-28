using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using ShopfrontPlain.Auth;
using ShopfrontPlain.Data;
using ShopfrontPlain.Http;

namespace ShopfrontPlain.Returns;

// Staff read every customer's returns, and accept or refuse the ones the check could not decide.
// Each read of a customer's return is recorded, and each move is in the return's history under
// the staff member who made it.
public static class StaffReturnsEndpoints
{
    public static RouteGroupBuilder MapStaffReturns(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/staff/returns").StaffOnly();
        group.MapGet("/", List);
        group.MapGet("/{id:guid}", Get);
        group.MapPost("/{id:guid}/accept", Accept);
        group.MapPost("/{id:guid}/refuse", Refuse);
        return group;
    }

    // The "returns" view as staff read it: every customer's returns, newest first.
    private static async Task<IResult> List(
        ClaimsPrincipal user,
        ShopDbContext db,
        TimeProvider clock,
        CancellationToken ct
    )
    {
        var returns = await db
            .OrderReturns.AsNoTracking()
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        var now = clock.GetUtcNow().UtcDateTime;
        foreach (var ret in returns)
            ReadAudit.Record(db, ret, user, now);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(
            returns.Select(r => new ReturnRow(r.Id, ReturnRules.Label(r.State), r.Reason))
        );
    }

    private static async Task<IResult> Get(
        Guid id,
        ClaimsPrincipal user,
        ShopDbContext db,
        TimeProvider clock,
        CancellationToken ct
    )
    {
        var ret = await db
            .OrderReturns.AsNoTracking()
            .SingleOrDefaultAsync(r => r.Id == id, ct)
            .ConfigureAwait(false);
        if (ret is null)
            return Problems.NotFound();
        ReadAudit.Record(db, ret, user, clock.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(ReturnDto.From(ret, staff: true));
    }

    // Accepted, the return is refunded: the worker schedules its refund, queued with the move.
    private static Task<IResult> Accept(
        Guid id,
        ClaimsPrincipal user,
        ShopDbContext db,
        TimeProvider clock,
        CancellationToken ct
    ) =>
        Decide(
            db,
            id,
            user,
            clock,
            ReturnRules.Accept,
            ReturnState.Refunding,
            (ret, now) =>
                db.ReturnApprovalJobs.Add(
                    new ReturnApprovalJob
                    {
                        ReturnId = ret.Id,
                        CustomerId = ret.CustomerId,
                        OrderId = ret.OrderId,
                        AcceptedBy = Caller.Id(user),
                        EnqueuedAt = now,
                    }
                ),
            ct
        );

    private static Task<IResult> Refuse(
        Guid id,
        ClaimsPrincipal user,
        ShopDbContext db,
        TimeProvider clock,
        CancellationToken ct
    ) => Decide(db, id, user, clock, ReturnRules.Refuse, ReturnState.Declined, alsoSave: null, ct);

    private static async Task<IResult> Decide(
        ShopDbContext db,
        Guid id,
        ClaimsPrincipal user,
        TimeProvider clock,
        string move,
        ReturnState to,
        Action<OrderReturn, DateTime>? alsoSave,
        CancellationToken ct
    )
    {
        var ret = await db
            .OrderReturns.SingleOrDefaultAsync(r => r.Id == id, ct)
            .ConfigureAwait(false);
        if (ret is null)
            return Problems.NotFound();
        if (ret.State != ReturnState.Unchecked)
            return Problems.NoTransition(ret.State.ToString(), move);

        var now = clock.GetUtcNow().UtcDateTime;
        ReturnRules.Move(db, ret, to, move, Caller.Id(user), now);
        // In the same transaction as the move: no queued refund without the state.
        alsoSave?.Invoke(ret, now);
        try
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another staff member decided it first. This one changes nothing.
            return Problems.Conflict();
        }
        return Results.Ok(ReturnDto.From(ret, staff: true));
    }
}
