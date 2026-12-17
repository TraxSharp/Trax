namespace ShopfrontPlain.Http;

// The body of every refusal: a code to branch on and a message to show.
public sealed record Problem(string Code, string Message);
