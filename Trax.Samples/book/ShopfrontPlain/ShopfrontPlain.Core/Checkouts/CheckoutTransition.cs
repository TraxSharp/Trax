namespace ShopfrontPlain.Checkouts;

// One row of a checkout's history: every move, and who or what made it.
public sealed class CheckoutTransition
{
    public long Id { get; set; }
    public Guid CheckoutId { get; set; }
    public CheckoutState? From { get; set; }
    public CheckoutState To { get; set; }
    public required string Move { get; set; }
    public required string Actor { get; set; }
    public DateTime At { get; set; }
}
