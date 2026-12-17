using System.Text.Json;
using Trax.Core.Extensions;

namespace ShopfrontRecordings;

// The persisted ids the storefront sends, read from the client manifest it is generated from: the
// hub runs only the documents it registered, so the recorder sends each by its id, never its text.
internal sealed class PersistedDocuments
{
    private readonly Dictionary<string, string> _checkout;

    private PersistedDocuments(
        Dictionary<string, string> checkout,
        string runProgress,
        string runProgressEvents
    )
    {
        _checkout = checkout;
        RunProgress = runProgress;
        RunProgressEvents = runProgressEvents;
    }

    // The query that reads a run's steps, and the subscription that follows them.
    public string RunProgress { get; }

    public string RunProgressEvents { get; }

    // The checkout's document for an operation: start, setLines, placeOrder, changed (the push).
    public string Checkout(string operation) =>
        _checkout.TryGetValue(operation, out var id)
            ? id
            : throw new InvalidOperationException($"The manifest has no checkout {operation}.");

    public static async Task<PersistedDocuments> Read()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "shop", "manifest.json");
        using var manifest = JsonDocument.Parse(
            await File.ReadAllTextAsync(path).ConfigureAwait(false)
        );
        var root = manifest.RootElement;

        var checkout = root.GetProperty("machines")
            .EnumerateArray()
            .Single(m =>
                string.Equals(m.GetProperty("id").GetString(), "checkout", StringComparison.Ordinal)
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

        return new PersistedDocuments(checkout, Progress("query"), Progress("subscription"));
    }
}
