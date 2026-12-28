namespace ShopfrontPlain.Checkouts;

public enum CheckoutState
{
    Cart = 0,
    Address = 1,
    Payment = 2,
    Placing = 3,
    Placed = 4,
    Failed = 5,
    Shipping = 6,
    Delivered = 7,
    Abandoned = 8,
}
