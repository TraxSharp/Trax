using ShopfrontPlain.PlaceOrder;
using ShopfrontPlain.Runs;

namespace ShopfrontPlain.Staff;

// Tells staff about every failed run of the work nobody waits for. A failed order is the
// customer's.
public sealed class StaffFailureHook(IStaffNotifier staff)
{
    public Task OnFailed(Run run, Exception exception, CancellationToken ct) =>
        string.Equals(run.Name, PlaceOrderService.Name, StringComparison.Ordinal)
            ? Task.CompletedTask
            : staff.Notify($"{run.Name} failed: {exception.Message}", ct);
}
