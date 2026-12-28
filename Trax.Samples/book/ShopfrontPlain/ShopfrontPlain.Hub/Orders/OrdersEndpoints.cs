using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using ShopfrontPlain.Auth;
using ShopfrontPlain.Data;
using ShopfrontPlain.Http;
using ShopfrontPlain.PlaceOrder;

namespace ShopfrontPlain.Orders;

public static class OrdersEndpoints
{
    public static RouteGroupBuilder MapOrders(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/orders").RequireAuthorization();
        group.MapGet("/", List);
        group.MapPost("/", Place);
        return group;
    }

    // No Where: the context's query filter shows a customer their own orders and staff all of them.
    private static async Task<IResult> List(ShopDbContext db, CancellationToken ct) =>
        Results.Ok(
            await db
                .Orders.AsNoTracking()
                .OrderBy(o => o.PlacedAt)
                .Select(o => new OrderRow(o.Id, o.CustomerId, o.Total, o.PlacedAt))
                .ToListAsync(ct)
                .ConfigureAwait(false)
        );

    // A customer places an order directly, without a checkout. Staff read orders but place none.
    private static async Task<IResult> Place(
        PlaceOrderInput? input,
        ClaimsPrincipal user,
        PlaceOrderService placeOrder,
        CancellationToken ct
    )
    {
        if (!user.IsInRole(Roles.Customer))
            return Problems.Forbidden();
        if (input?.Lines is null || input.PaymentToken is null)
            return Problems.InvalidInput("lines and paymentToken are required.");

        try
        {
            var (runId, output) = await placeOrder.Place(input, ct).ConfigureAwait(false);
            return Results.Ok(new PlacedOrder(runId, output));
        }
        catch (OrderRefusedException e)
        {
            return Problems.TrainError(e.Message);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Recorded on the run, with its message, which names the provider: not the
            // customer's to read.
            return Problems.TrainFailed();
        }
    }
}
