namespace ShopfrontPlain.Returns;

public sealed record ReturnDto(
    Guid Id,
    int Revision,
    string State,
    string? OrderId,
    string? Reason,
    DateTime Created,
    IReadOnlyList<string> AvailableMoves
)
{
    // The moves are the ones the reader may make: a customer's on their draft, staff's on a return
    // the check could not decide.
    public static ReturnDto From(OrderReturn ret, bool staff = false) =>
        new(
            ret.Id,
            ret.Revision,
            ret.State.ToString(),
            ret.OrderId,
            ret.Reason,
            ret.CreatedAt,
            ReturnRules.AvailableMoves(ret.State, staff)
        );
}
