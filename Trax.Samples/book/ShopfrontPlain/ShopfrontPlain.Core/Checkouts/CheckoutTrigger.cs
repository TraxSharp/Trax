namespace ShopfrontPlain.Checkouts;

// The events a customer sends.
public enum CheckoutTrigger
{
    SetLines = 0,
    SetAddress = 1,
    Back = 2,
    ChoosePayment = 3,
    PlaceOrder = 4,
    Retry = 5,
    StartOver = 6,
    Track = 7,
}
