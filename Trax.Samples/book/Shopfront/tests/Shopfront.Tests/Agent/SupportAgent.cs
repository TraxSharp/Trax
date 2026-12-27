using Shopfront.Tests.Generated;
using Trax.Client;

namespace Shopfront.Tests.Agent;

// A scripted stand-in for the support agent. It reads a customer's email, fills in their return
// and sends it, signed in with the SupportAgent role, through the storefront's generated client.
// A real shop puts a model where it reads the email; the hub holds either to the moves the
// features grant the agent. It reports what it did in terse status lines.
internal sealed class SupportAgent(ShopClient hub, TextWriter log)
{
    public async Task<Move> Handle(CustomerEmail email)
    {
        if (email.Why is { } why)
        {
            var described = await Fire(
                    "describe",
                    email.ReturnId,
                    new OrderReturnDescribeInput { OrderId = email.OrderId, Reason = why }
                )
                .ConfigureAwait(false);
            if (described.Problem is not null)
                return described;
        }
        return await Fire("send", email.ReturnId).ConfigureAwait(false);
    }

    // Fires one of the return's triggers; logs and returns the state it reached or the refusal.
    public async Task<Move> Fire(
        string trigger,
        Guid returnId,
        OrderReturnDescribeInput? input = null
    )
    {
        var returns = hub.OrderReturn;
        var requestId = $"agent-{Guid.NewGuid():N}";
        var answer = trigger switch
        {
            "describe" => await returns
                .DescribeAsync(returnId, input ?? new OrderReturnDescribeInput(), requestId)
                .ConfigureAwait(false),
            "send" => await returns.SendAsync(returnId, requestId).ConfigureAwait(false),
            "accept" => await returns.AcceptAsync(returnId, requestId).ConfigureAwait(false),
            _ => throw new ArgumentException(
                $"The agent has no trigger {trigger}.",
                nameof(trigger)
            ),
        };
        var move = Of(answer);
        await log.WriteLineAsync(
                move.Problem is null
                    ? $"return {returnId}: {trigger} ok, {move.State}"
                    : $"return {returnId}: {trigger} refused {move.Problem}: {move.Message}"
            )
            .ConfigureAwait(false);
        return move;
    }

    private static Move Of(TraxAnswer<OrderReturnSnapshot> answer) =>
        answer.Data?.Problem is { } problem
            ? new Move(State: null, problem.Code, problem.Message)
            : new Move(
                answer.Data?.State ?? throw new InvalidOperationException(answer.Message),
                Problem: null,
                Message: null
            );
}
