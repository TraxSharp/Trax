using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using ShopfrontPlain.Auth;
using ShopfrontPlain.Data;
using ShopfrontPlain.Http;

namespace ShopfrontPlain.Checkouts;

public static class CheckoutsEndpoints
{
    public static RouteGroupBuilder MapCheckouts(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/checkouts").RequireAuthorization();

        group.MapPost("/", Start);
        group.MapGet("/{id:guid}", Get);
        // One route for every event, named as CheckoutTrigger names it: /{id}/SetLines and so on.
        group.MapPost("/{id:guid}/{trigger}", Fire);
        return group;
    }

    private static async Task<IResult> Start(
        ClaimsPrincipal user,
        ShopDbContext db,
        TimeProvider clock,
        CancellationToken ct
    )
    {
        if (!user.IsInRole(Roles.Customer))
            return Problems.CannotStart();

        var checkout = CheckoutRules.Start(db, Caller.Id(user), clock.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(CheckoutDto.From(checkout));
    }

    private static async Task<IResult> Get(
        Guid id,
        ClaimsPrincipal user,
        ShopDbContext db,
        CancellationToken ct
    )
    {
        var checkout = await FindOwned(db, id, user, ct).ConfigureAwait(false);
        return checkout is null ? Problems.NotFound() : Results.Ok(CheckoutDto.From(checkout));
    }

    private static async Task<IResult> Fire(
        Guid id,
        string trigger,
        CheckoutInput? body,
        ClaimsPrincipal user,
        ShopDbContext db,
        TimeProvider clock,
        CancellationToken ct
    )
    {
        var checkout = await FindOwned(db, id, user, ct).ConfigureAwait(false);
        if (checkout is null)
            return Problems.NotFound();
        if (
            !Enum.TryParse<CheckoutTrigger>(trigger, ignoreCase: true, out var move)
            || !Enum.IsDefined(move)
        )
            return Problems.NoTransition(checkout.State.ToString(), trigger);
        if (CheckoutRules.CustomersOnly(move) && !user.IsInRole(Roles.Customer))
            return Problems.Forbidden();
        if (!CheckoutRules.AvailableEvents(checkout.State).Contains(move))
            return Problems.NoTransition(checkout.State.ToString(), move.ToString());

        var input = body ?? new CheckoutInput();
        if (CheckoutRules.MissingInput(move, input) is { } field)
            return Problems.InvalidInput($"{field} is required.");
        if (CheckoutRules.Guard(checkout, move, input) is { } reason)
            return Problems.GuardFailed(reason);

        var now = clock.GetUtcNow().UtcDateTime;
        CheckoutRules.Fire(db, checkout, move, input, checkout.CustomerId, now);
        try
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another request moved it first. This one changes nothing.
            return Problems.Conflict();
        }
        return Results.Ok(CheckoutDto.From(checkout));
    }

    // Someone else's checkout reads as missing, so an id gives nothing away.
    private static Task<Checkout?> FindOwned(
        ShopDbContext db,
        Guid id,
        ClaimsPrincipal user,
        CancellationToken ct
    )
    {
        var customerId = Caller.Id(user);
        return db.Checkouts.SingleOrDefaultAsync(c => c.Id == id && c.CustomerId == customerId, ct);
    }
}
