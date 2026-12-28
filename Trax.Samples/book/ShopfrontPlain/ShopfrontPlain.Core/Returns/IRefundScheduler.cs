namespace ShopfrontPlain.Returns;

// Schedules the refund of a return staff accepted. Throws when it cannot.
public interface IRefundScheduler
{
    Task ScheduleAsync(OrderReturn ret, string? orderId, DateTime now, CancellationToken ct);
}
