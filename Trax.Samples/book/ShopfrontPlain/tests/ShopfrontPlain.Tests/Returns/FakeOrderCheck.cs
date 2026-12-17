using ShopfrontPlain.Returns;

namespace ShopfrontPlain.Tests.Returns;

// A check whose answer the scenario decides: accepted, refused, failed or called off.
internal sealed class FakeOrderCheck : IOrderCheck
{
    public Func<Task<bool>> Answer { get; set; } = () => Task.FromResult(true);

    public Task<bool> IsTheirOrderAsync(string? orderId, string customerId, CancellationToken ct) =>
        Answer();
}
