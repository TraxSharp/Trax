using Microsoft.EntityFrameworkCore;
using ShopfrontPlain.Data;
using ShopfrontPlain.Http;

namespace ShopfrontPlain.Returns;

// A draft's two moves, made by its customer or by the support agent for them. The actor goes in
// the return's history; the check is still queued for the return's owner.
public static class ReturnMoves
{
    public static async Task<IResult> Describe(
        ShopDbContext db,
        DescribeReturn? body,
        OrderReturn? ret,
        string actor,
        TimeProvider clock,
        CancellationToken ct
    )
    {
        if (body?.OrderId is null || body.Reason is null)
            return Problems.InvalidInput("orderId and reason are required.");
        if (ret is null)
            return Problems.NotFound();
        if (ret.State != ReturnState.Draft)
            return Problems.NoTransition(ret.State.ToString(), ReturnRules.Describe);

        ret.OrderId = body.OrderId;
        ret.Reason = body.Reason;
        var now = clock.GetUtcNow().UtcDateTime;
        ReturnRules.Move(db, ret, ReturnState.Draft, ReturnRules.Describe, actor, now);
        return await Save(db, ret, ct).ConfigureAwait(false);
    }

    public static async Task<IResult> Send(
        ShopDbContext db,
        OrderReturn? ret,
        string actor,
        TimeProvider clock,
        CancellationToken ct
    )
    {
        if (ret is null)
            return Problems.NotFound();
        if (ret.State != ReturnState.Draft)
            return Problems.NoTransition(ret.State.ToString(), ReturnRules.Send);
        if (!ReturnRules.HasReason(ret))
            return Problems.GuardFailed(ReturnRules.NoReason);

        var now = clock.GetUtcNow().UtcDateTime;
        ReturnRules.Move(db, ret, ReturnState.Checking, ReturnRules.Send, actor, now);
        // Queued in the same transaction as the move: no job without the state, and no state
        // without the job.
        db.ReturnCheckJobs.Add(
            new ReturnCheckJob
            {
                ReturnId = ret.Id,
                CustomerId = ret.CustomerId,
                OrderId = ret.OrderId,
                EnqueuedAt = now,
            }
        );
        return await Save(db, ret, ct).ConfigureAwait(false);
    }

    private static async Task<IResult> Save(ShopDbContext db, OrderReturn ret, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another request moved it first, a second send say. This one changes nothing.
            return Problems.Conflict();
        }
        return Results.Ok(ReturnDto.From(ret));
    }
}
