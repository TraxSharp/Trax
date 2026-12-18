namespace ShopfrontPlain.Returns;

// Someone other than its owner, a staff member or the support agent, read a customer's return:
// one row per return per read, and per move the support agent made on it.
public sealed class StaffRead
{
    public long Id { get; set; }
    public Guid ReturnId { get; set; }
    public required string Actor { get; set; }
    public DateTime At { get; set; }
}
