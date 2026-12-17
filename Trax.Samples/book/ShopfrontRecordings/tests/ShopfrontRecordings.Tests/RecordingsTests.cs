using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;

namespace ShopfrontRecordings;

// Records the checkout for traxsharp.net's "The server holds the state" and prints the website's
// copy between markers, for save-recordings to write into Trax.Website/src/data. Run by hand, in
// the trax-test runner: trax-test book-recordings.
[TestFixture]
public sealed class RecordingsTests
{
    [Test]
    public async Task Checkout()
    {
        var documents = await PersistedDocuments.Read().ConfigureAwait(false);
        var shop = await Shop.Start().ConfigureAwait(false);
        await using (shop.ConfigureAwait(false))
        {
            var catalogue = await Catalogue().ConfigureAwait(false);
            var recordings = new List<JsonObject>();
            var failures = new List<string>();
            foreach (var scenario in CheckoutScenarios.All)
            {
                // One scenario that goes wrong still lets the others be recorded, so a run says
                // everything that is wrong at once.
                try
                {
                    var recording = await CheckoutTake
                        .Record(shop, documents, scenario, catalogue)
                        .ConfigureAwait(false);
                    Check(scenario, recording);
                    recordings.Add(recording);
                }
                catch (Exception ex)
                    when (ex is InvalidOperationException or TimeoutException or AssertionException)
                {
                    failures.Add($"{scenario.Key}: {ex.Message}");
                }
            }
            Assert.That(failures, Is.Empty);
            await Print(
                    "order-recordings.json",
                    await WebsiteCopy.Build(recordings).ConfigureAwait(false)
                )
                .ConfigureAwait(false);
        }
    }

    // What each scenario must show: the end it was recorded for on both screens, and the orders,
    // and so payments, it made.
    private static void Check(CheckoutScenario scenario, JsonObject recording)
    {
        var events = recording["events"]?.AsArray() ?? [];
        var pushed = events
            .Where(e =>
                string.Equals(e?["kind"]?.GetValue<string>(), "push", StringComparison.Ordinal)
            )
            .Select(e => e?["state"]?.GetValue<string>())
            .ToList();
        Assert.That(pushed, Does.Contain(scenario.End), scenario.Key);
        var expected = string.Equals(scenario.End, "Placed", StringComparison.Ordinal) ? 1 : 0;
        Assert.That(
            recording["orders"]?.GetValue<int>(),
            Is.EqualTo(expected),
            $"{scenario.Key}: orders"
        );
        if (scenario.Presses > 1)
            Assert.That(
                events.Count(e => e?["replayed"]?.GetValue<bool>() is true),
                Is.EqualTo(scenario.Presses - 1),
                $"{scenario.Key}: replayed presses"
            );
    }

    private static async Task<IReadOnlyDictionary<string, (string Name, decimal Price)>> Catalogue()
    {
        var db = Shop.Database();
        await using (db.ConfigureAwait(false))
        {
            return await db
                .Products.ToDictionaryAsync(
                    p => p.Sku,
                    p => (p.Name, p.Price),
                    StringComparer.Ordinal
                )
                .ConfigureAwait(false);
        }
    }

    // One line of JSON between markers. Written to the test's output, which the console logger
    // prints at detailed verbosity, and to its progress, which it prints at any.
    private static async Task Print(string name, JsonObject recording)
    {
        var text = $"--- recording {name} ---\n{recording.ToJsonString()}\n--- end recording ---";
        await TestContext.Out.WriteLineAsync(text).ConfigureAwait(false);
        await TestContext.Progress.WriteLineAsync(text).ConfigureAwait(false);
    }
}
