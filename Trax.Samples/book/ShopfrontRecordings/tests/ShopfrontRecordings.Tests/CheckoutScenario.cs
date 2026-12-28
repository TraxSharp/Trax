namespace ShopfrontRecordings;

// One recording of the checkout: what goes in the cart, how it is paid for, how many times Place
// order is pressed, and the state the checkout must end in. Held says the fraud check must hold
// the order. Outsider says Grace, another customer, tries to follow and read the checkout. Injected says what the recorder changed in the shop to make it happen, when it
// changed anything.
internal sealed record CheckoutScenario(
    string Key,
    string Title,
    string Caption,
    IReadOnlyList<CartPick> Cart,
    string PaymentToken,
    int Presses,
    string End,
    string? Injected = null,
    bool Held = false,
    bool Outsider = false
);
