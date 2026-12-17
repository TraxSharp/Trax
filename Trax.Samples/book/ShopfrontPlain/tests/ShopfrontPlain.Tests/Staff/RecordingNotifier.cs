using ShopfrontPlain.Staff;

namespace ShopfrontPlain.Tests.Staff;

internal sealed class RecordingNotifier : IStaffNotifier
{
    public List<string> Messages { get; } = [];

    public Task Notify(string message, CancellationToken cancellationToken)
    {
        Messages.Add(message);
        return Task.CompletedTask;
    }
}
