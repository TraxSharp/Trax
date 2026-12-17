using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using ShopfrontPlain.Auth;
using ShopfrontPlain.Data;
using ShopfrontPlain.Http;

namespace ShopfrontPlain.Returns;

public static class ReturnsEndpoints
{
    public static RouteGroupBuilder MapReturns(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/returns")
            .RequireAuthorization()
            .AddEndpointFilter(CustomersOnly);

        group.MapPost("/", Start);
        group.MapGet("/", List);
        group.MapGet("/{id:guid}", Get);
        group.MapPost("/{id:guid}/describe", Describe);
        group.MapPost("/{id:guid}/send", Send);
        return group;
    }

    // A role check here rather than a policy, so the refusal carries the problem body.
    private static ValueTask<object?> CustomersOnly(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next
    ) =>
        context.HttpContext.User.IsInRole(Roles.Customer)
            ? next(context)
            : ValueTask.FromResult<object?>(Problems.Forbidden());

    private static string CustomerId(ClaimsPrincipal user) =>
        user.Identity?.Name ?? throw new InvalidOperationException("A signed-in caller has no id.");

    private static async Task<IResult> Start(
        ClaimsPrincipal user,
        ShopDbContext db,
        TimeProvider clock,
        CancellationToken ct
    )
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var ret = new OrderReturn
        {
            Id = Guid.NewGuid(),
            CustomerId = CustomerId(user),
            State = ReturnState.Draft,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.OrderReturns.Add(ret);
        db.ReturnTransitions.Add(
            new ReturnTransition
            {
                ReturnId = ret.Id,
                To = ReturnState.Draft,
                Move = "Start",
                Actor = ret.CustomerId,
                At = now,
            }
        );
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(ReturnDto.From(ret));
    }

    private static async Task<IResult> Get(
        Guid id,
        ClaimsPrincipal user,
        ShopDbContext db,
        CancellationToken ct
    )
    {
        var ret = await FindOwned(db, id, user, ct).ConfigureAwait(false);
        return ret is null ? Problems.NotFound() : Results.Ok(ReturnDto.From(ret));
    }

    // The "returns" view: the caller's returns, newest first.
    private static async Task<IResult> List(
        ClaimsPrincipal user,
        ShopDbContext db,
        CancellationToken ct
    )
    {
        var customerId = CustomerId(user);
        var returns = await db
            .OrderReturns.AsNoTracking()
            .Where(r => r.CustomerId == customerId)
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        return Results.Ok(
            returns.Select(r => new ReturnRow(r.Id, ReturnRules.Label(r.State), r.Reason))
        );
    }

    private static async Task<IResult> Describe(
        Guid id,
        DescribeReturn? body,
        ClaimsPrincipal user,
        ShopDbContext db,
        TimeProvider clock,
        CancellationToken ct
    )
    {
        if (body?.OrderId is null || body.Reason is null)
            return Problems.InvalidInput("orderId and reason are required.");

        var ret = await FindOwned(db, id, user, ct).ConfigureAwait(false);
        if (ret is null)
            return Problems.NotFound();
        if (ret.State != ReturnState.Draft)
            return Problems.NoTransition(ret.State.ToString(), ReturnRules.Describe);

        ret.OrderId = body.OrderId;
        ret.Reason = body.Reason;
        var now = clock.GetUtcNow().UtcDateTime;
        ReturnRules.Move(db, ret, ReturnState.Draft, ReturnRules.Describe, ret.CustomerId, now);
        return await Save(db, ret, ct).ConfigureAwait(false);
    }

    private static async Task<IResult> Send(
        Guid id,
        ClaimsPrincipal user,
        ShopDbContext db,
        TimeProvider clock,
        CancellationToken ct
    )
    {
        var ret = await FindOwned(db, id, user, ct).ConfigureAwait(false);
        if (ret is null)
            return Problems.NotFound();
        if (ret.State != ReturnState.Draft)
            return Problems.NoTransition(ret.State.ToString(), ReturnRules.Send);
        if (!ReturnRules.HasReason(ret))
            return Problems.GuardFailed(ReturnRules.NoReason);

        var now = clock.GetUtcNow().UtcDateTime;
        ReturnRules.Move(db, ret, ReturnState.Checking, ReturnRules.Send, ret.CustomerId, now);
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

    // Someone else's return reads as missing, so an id gives nothing away.
    private static Task<OrderReturn?> FindOwned(
        ShopDbContext db,
        Guid id,
        ClaimsPrincipal user,
        CancellationToken ct
    )
    {
        var customerId = CustomerId(user);
        return db.OrderReturns.SingleOrDefaultAsync(
            r => r.Id == id && r.CustomerId == customerId,
            ct
        );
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
