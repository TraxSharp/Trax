namespace ShopfrontPlain.Returns;

// A row of the "returns" view.
public sealed record ReturnRow(Guid Id, string Status, string? Reason);
