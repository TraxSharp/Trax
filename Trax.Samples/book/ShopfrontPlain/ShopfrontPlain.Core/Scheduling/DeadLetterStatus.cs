namespace ShopfrontPlain.Scheduling;

public enum DeadLetterStatus
{
    AwaitingIntervention = 0,
    Requeued = 1,
    Acknowledged = 2,
}
