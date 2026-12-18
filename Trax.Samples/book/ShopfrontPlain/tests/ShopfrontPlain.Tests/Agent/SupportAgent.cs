using System.Net.Http.Json;
using ShopfrontPlain.Http;
using ShopfrontPlain.Returns;

namespace ShopfrontPlain.Tests.Agent;

// A scripted stand-in for the support agent. It reads a customer's email, fills in their return
// and sends it, signed in with the SupportAgent role, through the support routes. A real shop
// puts a model where it reads the email; the hub's routes hold either to the agent's moves. It
// reports what it did in terse status lines.
internal sealed class SupportAgent(HttpClient hub, TextWriter log)
{
    public async Task<Move> Handle(CustomerEmail email)
    {
        if (email.Why is { } why)
        {
            var described = await Fire(
                    "describe",
                    email.ReturnId,
                    new DescribeReturn(email.OrderId, why)
                )
                .ConfigureAwait(false);
            if (described.Problem is not null)
                return described;
        }
        return await Fire("send", email.ReturnId).ConfigureAwait(false);
    }

    // Makes one move on the return; logs and returns the state it reached or the refusal. A
    // draft's moves are the support routes'; accepting and refusing are on the staff routes only.
    public async Task<Move> Fire(string trigger, Guid returnId, object? input = null)
    {
        var path = trigger is "describe" or "send"
            ? $"/api/support/returns/{returnId}/{trigger}"
            : $"/api/staff/returns/{returnId}/{trigger}";
        var response = input is null
            ? await hub.PostAsync(path, content: null).ConfigureAwait(false)
            : await hub.PostAsJsonAsync(path, input).ConfigureAwait(false);
        Move move;
        if (response.IsSuccessStatusCode)
        {
            var ret = await response.Content.ReadFromJsonAsync<ReturnDto>().ConfigureAwait(false);
            move = new Move(ret?.State, Problem: null, Message: null);
        }
        else
        {
            var problem = await response.Content.ReadFromJsonAsync<Problem>().ConfigureAwait(false);
            move = new Move(State: null, problem?.Code, problem?.Message);
        }
        await log.WriteLineAsync(
                move.Problem is null
                    ? $"return {returnId}: {trigger} ok, {move.State}"
                    : $"return {returnId}: {trigger} refused {move.Problem}: {move.Message}"
            )
            .ConfigureAwait(false);
        return move;
    }
}
