using System.Collections.Concurrent;
using System.Globalization;
using Trax.Samples.ContractSchema.Widgets.Tracker.Items;

namespace Trax.Samples.ContractSchema.Widgets.Tracker;

/// <summary>
/// The items Widgets knows, in memory: one pull request to start with, and each piece of work
/// filed through Tracker after it.
/// </summary>
public sealed class WidgetCatalog
{
    /// <summary>The owner and repository every item here belongs to.</summary>
    public const string Owner = "acme";

    /// <summary>The repository every item here belongs to.</summary>
    public const string Repo = "widgets";

    private readonly ConcurrentDictionary<int, ItemAnswer> _items = new()
    {
        [7] = new ItemAnswer(
            ItemKind.PullRequest,
            "Restock the blue widgets",
            [new ItemNote("review requested", "https://widgets.example/acme/widgets/7")]
        ),
    };

    private int _last = 7;

    /// <summary>The item, or null when Widgets does not know it.</summary>
    public ItemAnswer? Find(string owner, string repo, int number) =>
        string.Equals(owner, Owner, StringComparison.Ordinal)
        && string.Equals(repo, Repo, StringComparison.Ordinal)
            ? _items.GetValueOrDefault(number)
            : null;

    /// <summary>Files a new item and answers its address.</summary>
    public string File(string title, ItemKind kind)
    {
        var number = Interlocked.Increment(ref _last);
        _items[number] = new ItemAnswer(kind, title, []);
        return "https://widgets.example/acme/widgets/"
            + number.ToString(CultureInfo.InvariantCulture);
    }
}
