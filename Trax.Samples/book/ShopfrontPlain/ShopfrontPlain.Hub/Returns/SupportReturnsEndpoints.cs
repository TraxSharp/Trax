using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using ShopfrontPlain.Auth;
using ShopfrontPlain.Data;
using ShopfrontPlain.Http;

namespace ShopfrontPlain.Returns;

// The support agent fills in and sends a customer's return for them, from their email. It reads
// any customer's return and makes a draft's two moves on it, each recorded; accepting and
// refusing stay staff's, whose routes refuse the agent.
public static class SupportReturnsEndpoints
{
    public static RouteGroupBuilder MapSupportReturns(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/support/returns").SupportAgentOnly();
        group.MapGet("/{id:guid}", Get);
        group.MapPost("/{id:guid}/describe", Describe);
        group.MapPost("/{id:guid}/send", Send);
        return group;
    }

    private static async Task<IResult> Get(
        Guid id,
        ClaimsPrincipal user,
        ShopDbContext db,
        TimeProvider clock,
        CancellationToken ct
    )
    {
        var ret = await Find(db, id, user, clock, ct).ConfigureAwait(false);
        if (ret is null)
            return Problems.NotFound();
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(ReturnDto.From(ret));
    }

    private static async Task<IResult> Describe(
        Guid id,
        DescribeReturn? body,
        ClaimsPrincipal user,
        ShopDbContext db,
        TimeProvider clock,
        CancellationToken ct
    ) =>
        await ReturnMoves
            .Describe(
                db,
                body,
                await Find(db, id, user, clock, ct).ConfigureAwait(false),
                Caller.Id(user),
                clock,
                ct
            )
            .ConfigureAwait(false);

    private static async Task<IResult> Send(
        Guid id,
        ClaimsPrincipal user,
        ShopDbContext db,
        TimeProvider clock,
        CancellationToken ct
    ) =>
        await ReturnMoves
            .Send(
                db,
                await Find(db, id, user, clock, ct).ConfigureAwait(false),
                Caller.Id(user),
                clock,
                ct
            )
            .ConfigureAwait(false);

    // Any customer's return, with the read recorded for the move's save to write.
    private static async Task<OrderReturn?> Find(
        ShopDbContext db,
        Guid id,
        ClaimsPrincipal user,
        TimeProvider clock,
        CancellationToken ct
    )
    {
        var ret = await db
            .OrderReturns.SingleOrDefaultAsync(r => r.Id == id, ct)
            .ConfigureAwait(false);
        if (ret is not null)
            ReadAudit.Record(db, ret, user, clock.GetUtcNow().UtcDateTime);
        return ret;
    }
}
