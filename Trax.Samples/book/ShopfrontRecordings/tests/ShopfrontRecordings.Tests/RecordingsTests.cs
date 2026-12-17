using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;

namespace ShopfrontRecordings;

// Records the shop for traxsharp.net: the checkout ("The server holds the state"), the fraud
// check on three first orders, fulfilment resuming after a crash, and a checkout followed live.
// Prints the website's copies between markers, for save-recordings to write into
// Trax.Website/src/data. Run by hand, in the trax-test runner: trax-test book-recordings.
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

    // The fraud check on three first orders, on a shop of its own so the checkouts above take no
    // stock these need.
    [Test]
    public async Task Fraud()
    {
        var documents = await PersistedDocuments.Read().ConfigureAwait(false);
        var shop = await Shop.Start().ConfigureAwait(false);
        await using (shop.ConfigureAwait(false))
        {
            var catalogue = await Catalogue().ConfigureAwait(false);
            var recordings = new List<JsonObject>();
            var failures = new List<string>();
            foreach (var scenario in FraudScenarios.All)
            {
                try
                {
                    var recording = await CheckoutTake
                        .Record(shop, documents, scenario, catalogue)
                        .ConfigureAwait(false);
                    Check(scenario, recording);
                    CheckDecision(scenario, recording);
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
                    "fraud-recordings.json",
                    await WebsiteCopy.Build(recordings).ConfigureAwait(false)
                )
                .ConfigureAwait(false);
        }
    }

    // Fulfilment killed while it packs and resumed from its checkpoint, on a shop whose worker is
    // a process of its own. The label is bought once, by the run the crash cut short.
    [Test]
    public async Task Fulfilment()
    {
        var documents = await PersistedDocuments.Read().ConfigureAwait(false);
        var shop = await Shop.Start(withWorker: false).ConfigureAwait(false);
        await using (shop.ConfigureAwait(false))
        {
            var catalogue = await Catalogue().ConfigureAwait(false);
            var recording = await FulfilmentTake
                .Record(shop, documents, catalogue)
                .ConfigureAwait(false);
            Assert.That(recording["labelsBought"]?.GetValue<int>(), Is.EqualTo(1));
            var resumedSteps = recording["events"]
                ?.AsArray()
                .Where(e =>
                    string.Equals(e?["kind"]?.GetValue<string>(), "step", StringComparison.Ordinal)
                    && e?["run"]?.GetValue<int>() == 2
                )
                .Select(e => e?["step"]?.GetValue<string>())
                .ToList();
            Assert.That(resumedSteps, Does.Not.Contain("BuyLabelJunction"));
            Assert.That(resumedSteps, Does.Contain("PackOrderJunction"));
            await Print(
                    "fulfilment-recordings.json",
                    await FulfilmentCopy.Build(recording).ConfigureAwait(false)
                )
                .ConfigureAwait(false);
        }
    }

    // One checkout followed on the customer's laptop and phone, and another customer refused when
    // he asks for it.
    [Test]
    public async Task Live()
    {
        var documents = await PersistedDocuments.Read().ConfigureAwait(false);
        var shop = await Shop.Start().ConfigureAwait(false);
        await using (shop.ConfigureAwait(false))
        {
            var catalogue = await Catalogue().ConfigureAwait(false);
            var scenario = new CheckoutScenario(
                "followed",
                "Followed on two screens",
                "She checks out on her laptop and her phone follows. Another customer asks for her checkout by its id.",
                [new("MUG", 1)],
                CheckoutScenarios.Card,
                Presses: 1,
                End: "Placed",
                Outsider: true
            );
            var recording = await CheckoutTake
                .Record(shop, documents, scenario, catalogue)
                .ConfigureAwait(false);
            Check(scenario, recording);
            var outsider = recording["events"]
                ?.AsArray()
                .Where(e =>
                    string.Equals(
                        e?["kind"]?.GetValue<string>(),
                        "outsider",
                        StringComparison.Ordinal
                    )
                )
                .ToList();
            Assert.That(outsider, Is.Not.Empty, "the outsider heard nothing at all");
            Assert.That(
                outsider?.Select(e => e?["payload"]?.ToJsonString() ?? ""),
                Has.None.Contains("\"state\":\"Placed\""),
                "the outsider saw her checkout"
            );
            await Print(
                    "live-recordings.json",
                    await WebsiteCopy.Build([recording]).ConfigureAwait(false)
                )
                .ConfigureAwait(false);
        }
    }

    // The live rule holds first orders from 100 and the candidate from 60: the decision the run
    // recorded must say so for the order's total.
    private static void CheckDecision(CheckoutScenario scenario, JsonObject recording)
    {
        var total = recording["cart"]?["total"]?.GetValue<decimal>() ?? 0m;
        var decision = recording["decision"]?.AsObject();
        Assert.That(decision, Is.Not.Null, scenario.Key);
        var live = decision?["live"]?.GetValue<double>();
        var candidate = decision?["candidate"]?.GetValue<double>();
        Assert.That(live, Is.EqualTo(total >= 100m ? 1d : 0d), $"{scenario.Key}: live");
        Assert.That(candidate, Is.EqualTo(total >= 60m ? 1d : 0d), $"{scenario.Key}: candidate");
        Assert.That(
            decision?["agrees"]?.GetValue<bool>(),
            Is.EqualTo(live == candidate),
            $"{scenario.Key}: agrees"
        );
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
