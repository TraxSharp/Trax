namespace ShopfrontPlain.Hosting;

// One kind of work the worker loops on. The tests call it directly.
public interface IJobRunner
{
    // Does one piece of the work. False when there was none.
    Task<bool> RunOnceAsync(CancellationToken ct);
}
