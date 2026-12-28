namespace ShopfrontRecordings;

// One line of a scenario's cart: a product and how many.
internal sealed record CartPick(string Sku, int Quantity);
