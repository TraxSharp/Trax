namespace ShopfrontPlain.Tests.Agent;

// An email from a customer about a return they started: which return, which order, and what they
// wrote. Why is null when the email does not say.
internal sealed record CustomerEmail(Guid ReturnId, string OrderId, string? Why);
