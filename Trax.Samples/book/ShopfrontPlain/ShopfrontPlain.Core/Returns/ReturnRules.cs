using ShopfrontPlain.Data;

namespace ShopfrontPlain.Returns;

// A return's rules, shared by the hub's endpoints and the worker's check.
public static class ReturnRules
{
    public const string Describe = "Describe";
    public const string Send = "Send";
    public const string NoReason = "Say why you are sending it back.";

    public static IReadOnlyList<string> AvailableMoves(ReturnState state) =>
        state == ReturnState.Draft ? [Describe, Send] : [];

    public static bool HasReason(OrderReturn ret) => !string.IsNullOrEmpty(ret.Reason);

    // The "returns" view's status column.
    public static string Label(ReturnState state) =>
        state switch
        {
            ReturnState.Draft => "Not sent",
            ReturnState.Checking => "Being checked",
            ReturnState.Accepted => "Accepted",
            ReturnState.Refused => "Refused",
            ReturnState.Unchecked => "Not checked yet",
            _ => throw new ArgumentOutOfRangeException(nameof(state), state, message: null),
        };

    // Moves the return and adds its history row. The caller saves both in one SaveChanges.
    public static void Move(
        ShopDbContext db,
        OrderReturn ret,
        ReturnState to,
        string move,
        string actor,
        DateTime now
    )
    {
        db.ReturnTransitions.Add(
            new ReturnTransition
            {
                ReturnId = ret.Id,
                From = ret.State,
                To = to,
                Move = move,
                Actor = actor,
                At = now,
            }
        );
        ret.State = to;
        ret.Revision++;
        ret.UpdatedAt = now;
    }
}
