namespace ShopfrontPlain.Fulfilment;

// Stored on the run as its checkpoint once bought, so a resume packs under it.
public sealed record ShippingLabel(string TrackingNumber, decimal Price);
