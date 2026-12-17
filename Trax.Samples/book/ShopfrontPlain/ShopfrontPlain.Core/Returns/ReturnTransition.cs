namespace ShopfrontPlain.Returns;

// One row of a return's history: every move, and who made it.
public sealed class ReturnTransition
{
    public long Id { get; set; }
    public Guid ReturnId { get; set; }
    public ReturnState? From { get; set; }
    public ReturnState To { get; set; }
    public required string Move { get; set; }
    public required string Actor { get; set; }
    public DateTime At { get; set; }
}
