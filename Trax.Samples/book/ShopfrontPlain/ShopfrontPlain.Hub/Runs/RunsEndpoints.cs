using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using ShopfrontPlain.Auth;
using ShopfrontPlain.Data;
using ShopfrontPlain.Http;
using ShopfrontPlain.PlaceOrder;

namespace ShopfrontPlain.Runs;

public static class RunsEndpoints
{
    public static RouteHandlerBuilder MapRuns(this IEndpointRouteBuilder app) =>
        app.MapGet("/api/runs/{id:guid}", Get).RequireAuthorization();

    // A run is its customer's to follow, and staff's. Anyone else's reads as missing.
    private static async Task<IResult> Get(
        Guid id,
        ClaimsPrincipal user,
        ShopDbContext db,
        CancellationToken ct
    )
    {
        var customerId = Caller.Id(user);
        var staff = user.IsInRole(Roles.Staff);
        var run = await db
            .Runs.AsNoTracking()
            .SingleOrDefaultAsync(r => r.Id == id && (staff || r.CustomerId == customerId), ct)
            .ConfigureAwait(false);
        if (run is null)
            return Problems.NotFound();

        var steps = await db
            .RunSteps.AsNoTracking()
            .Where(s => s.RunId == id)
            .OrderBy(s => s.Id)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        var refused = string.Equals(
            run.FailureException,
            nameof(OrderRefusedException),
            StringComparison.Ordinal
        );
        return Results.Ok(
            new RunDto(
                run.Id,
                run.Name,
                run.State.ToString(),
                [
                    .. steps.Select(s => new RunStepDto(
                        s.Name,
                        s.State.ToString(),
                        s.StartedAt,
                        s.EndedAt,
                        s.FailureClass?.ToString()
                    )),
                ],
                refused ? run.FailureReason : null
            )
        );
    }
}
