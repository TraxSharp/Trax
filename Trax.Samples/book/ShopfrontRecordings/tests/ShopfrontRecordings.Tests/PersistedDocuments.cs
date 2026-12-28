using System.Text.Json;
using Trax.Core.Extensions;

namespace ShopfrontRecordings;

// The persisted ids the storefront sends, read from the client manifest it is generated from: the
// hub runs only the documents it registered, so the recorder sends each by its id, never its text.
internal sealed class PersistedDocuments
{
    private readonly Dictionary<string, string> _checkout;
    private readonly Dictionary<string, string> _return;

    private PersistedDocuments(
        Dictionary<string, string> checkout,
        Dictionary<string, string> @return,
        string runProgress,
        string runProgressEvents,
        string returns
    )
    {
        _checkout = checkout;
        _return = @return;
        RunProgress = runProgress;
        RunProgressEvents = runProgressEvents;
        Returns = returns;
    }

    // The query that reads a run's steps, and the subscription that follows them.
    public string RunProgress { get; }

    public string RunProgressEvents { get; }

    // The returns view: each return the caller may read, with its status as the view labels it.
    public string Returns { get; }

    // The checkout's document for an operation: start, setLines, placeOrder, changed (the push).
    public string Checkout(string operation) =>
        _checkout.TryGetValue(operation, out var id)
            ? id
            : throw new InvalidOperationException($"The manifest has no checkout {operation}.");

    // The return's document for an operation: start, describe, send, accept, get.
    public string Return(string operation) =>
        _return.TryGetValue(operation, out var id)
            ? id
            : throw new InvalidOperationException($"The manifest has no return {operation}.");

    public static async Task<PersistedDocuments> Read()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "shop", "manifest.json");
        using var manifest = JsonDocument.Parse(
            await File.ReadAllTextAsync(path).ConfigureAwait(false)
        );
        var root = manifest.RootElement;

        Dictionary<string, string> Machine(string machine) =>
            root.GetProperty("machines")
                .EnumerateArray()
                .Single(m =>
                    string.Equals(
                        m.GetProperty("id").GetString(),
                        machine,
                        StringComparison.Ordinal
                    )
                )
                .GetProperty("documents")
                .EnumerateArray()
                .ToDictionary(
                    d => d.GetProperty("operation").GetString().NotNull(),
                    d => d.GetProperty("id").GetString().NotNull(),
                    StringComparer.Ordinal
                );

        string Progress(string operation) =>
            root.GetProperty("progress")
                .EnumerateArray()
                .Single(p =>
                    string.Equals(
                        p.GetProperty("operation").GetString(),
                        operation,
                        StringComparison.Ordinal
                    )
                )
                .GetProperty("id")
                .GetString()
                .NotNull();

        string View(string operation) =>
            root.GetProperty("views")
                .EnumerateArray()
                .Single(v =>
                    string.Equals(
                        v.GetProperty("operation").GetString(),
                        operation,
                        StringComparison.Ordinal
                    )
                )
                .GetProperty("id")
                .GetString()
                .NotNull();

        return new PersistedDocuments(
            Machine("checkout"),
            Machine("order-return"),
            Progress("query"),
            Progress("subscription"),
            View("returns")
        );
    }
}
