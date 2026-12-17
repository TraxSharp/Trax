namespace ShopfrontPlain.Scheduling;

// What a staff action did, and the run it queued, if any.
public sealed record Outcome(bool Success, string Message, Guid? RunId = null);
