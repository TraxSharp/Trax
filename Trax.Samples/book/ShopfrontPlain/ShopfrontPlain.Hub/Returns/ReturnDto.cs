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
    public static ReturnDto From(OrderReturn ret) =>
        new(
            ret.Id,
            ret.Revision,
            ret.State.ToString(),
            ret.OrderId,
            ret.Reason,
            ret.CreatedAt,
            ReturnRules.AvailableMoves(ret.State)
        );
}
