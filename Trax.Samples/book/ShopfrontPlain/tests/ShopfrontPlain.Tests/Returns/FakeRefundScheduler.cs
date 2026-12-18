using ShopfrontPlain.Returns;

namespace ShopfrontPlain.Tests.Returns;

// A refund scheduling whose answer the scenario decides: scheduled, failed or called off.
internal sealed class FakeRefundScheduler : IRefundScheduler
{
    public Func<Task> Answer { get; set; } = () => Task.CompletedTask;

    public Task ScheduleAsync(
        OrderReturn ret,
        string? orderId,
        DateTime now,
        CancellationToken ct
    ) => Answer();
}
