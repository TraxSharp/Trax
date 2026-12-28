namespace Shopfront.Trains.RefundReturn.Models;

// How much goes back, and why that much.
public sealed record RefundAmount(decimal Amount, string Why);
