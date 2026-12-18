namespace ShopfrontPlain.Returns;

public enum ReturnState
{
    Draft = 0,
    Checking = 1,
    Accepted = 2,
    Refused = 3,
    Unchecked = 4,
    Refunding = 5,
    Declined = 6,
}
