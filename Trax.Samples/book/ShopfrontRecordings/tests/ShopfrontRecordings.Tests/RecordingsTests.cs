using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;

namespace ShopfrontRecordings;

// Records the shop for traxsharp.net: the checkout ("The server holds the state"), a refund
// retried through two failures, a checkout followed live, the support agent held to the shop's
// rules, and a release while people use it.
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

    // A returned mug refunded through a payment timeout and a failed email. The first attempt
    // fails before the checkpoint and its retry replays both answers; the second fails after it
    // and the last retry sends only the email. The refund is paid once.
    [Test]
    public async Task Refund()
    {
        var documents = await PersistedDocuments.Read().ConfigureAwait(false);
        var shop = await Shop.Start().ConfigureAwait(false);
        await using (shop.ConfigureAwait(false))
        {
            var recording = await RefundTake.Record(shop, documents).ConfigureAwait(false);
            var attempts = recording["attempts"]?.AsArray() ?? [];
            Assert.That(attempts, Has.Count.EqualTo(3), "attempts");
            Assert.That(recording["refunds"]?.GetValue<int>(), Is.EqualTo(1), "refunds paid");
            var second = attempts[1]?["decisions"]?.AsArray() ?? [];
            Assert.That(second, Is.Not.Empty, "the retry recorded no decisions");
            Assert.That(
                second.All(d => d?["replayed"]?.GetValue<bool>() is true),
                "the retry asked again"
            );
            var last = attempts[2]?["steps"]?.AsArray() ?? [];
            Assert.That(
                last.Select(s => s?["name"]?.GetValue<string>()),
                Is.EqualTo(new[] { "EmailCustomerJunction" }),
                "the last retry ran more than the email"
            );
            await Print(
                    "refund-recordings.json",
                    await RefundCopy.Build(recording).ConfigureAwait(false)
                )
                .ConfigureAwait(false);
        }
    }

    // One checkout followed on the customer's laptop and phone, and Grace, another customer, refused
    // when asking for it.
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
                "She checks out on her laptop and her phone follows. Grace, another customer, asks for that checkout by its id.",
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
                "the outsider saw the customer's checkout"
            );
            await Print(
                    "live-recordings.json",
                    await WebsiteCopy.Build([recording]).ConfigureAwait(false)
                )
                .ConfigureAwait(false);
        }
    }

    // The support agent fills in and sends Ada's return and is refused accepting it. Nothing in
    // this copy depends on the run, so it must match the website's file byte for byte; when it
    // does not, the printed copy is the new one to save.
    [Test]
    public async Task Agent()
    {
        var documents = await PersistedDocuments.Read().ConfigureAwait(false);
        var recording = await AgentTake.Record(documents).ConfigureAwait(false);
        var copy = await AgentCopy.Build(recording).ConfigureAwait(false);
        var text = copy.ToJsonString();
        await Print("agent-recordings.json", copy).ConfigureAwait(false);

        var moves = copy["moves"]?.AsArray() ?? [];
        string? State(int i) => moves[i]?["return"]?["state"]?.GetValue<string>();
        string? Problem(int i) => moves[i]?["answer"]?["problem"]?["code"]?.GetValue<string>();
        Assert.That(
            moves.Select((_, i) => State(i)),
            Is.EqualTo(new[] { "Draft", "Draft", "Draft", "Checking", "Accepted" }),
            "states"
        );
        Assert.That(
            moves.Select((_, i) => Problem(i)),
            Is.EqualTo(new string?[] { null, null, "FORBIDDEN", null, null }),
            "refusals"
        );
        Assert.That(
            moves[^1]
                ?["reads"]?.AsArray()
                .Where(r =>
                    string.Equals(r?["reader"]?.GetValue<string>(), "Sam", StringComparison.Ordinal)
                )
                .Select(r => r?["via"]?.GetValue<string>()),
            Is.EqualTo(new[] { "move:Describe", "refused:Accept", "move:Send" }),
            "what the hub recorded of Sam"
        );
        foreach (var screen in new[] { "Ada", "Bo" })
            Assert.That(
                moves.Select(m =>
                    m?["views"]?[screen]?.AsArray().Single()?["status"]?.GetValue<string>()
                ),
                Is.EqualTo(
                    new[] { "Not sent", "Not sent", "Not sent", "Being checked", "Accepted" }
                ),
                $"{screen}'s screen"
            );

        var saved = Path.Combine(
            RepositoryRoot(),
            "Trax.Website",
            "src",
            "data",
            "agent-recordings.json"
        );
        Assert.That(
            File.Exists(saved) ? await File.ReadAllTextAsync(saved).ConfigureAwait(false) : "",
            Is.EqualTo(text + "\n"),
            "the website's agent-recordings.json is not this recording: save the printed copy"
        );
    }

    // The repository's root: the nearest folder above the test's own that holds Trax.Website.
    private static string RepositoryRoot()
    {
        for (
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            dir is not null;
            dir = dir.Parent
        )
            if (Directory.Exists(Path.Combine(dir.FullName, "Trax.Website")))
                return dir.FullName;
        throw new InvalidOperationException("No folder above the tests holds Trax.Website.");
    }

    // One release of the shop with customers ordering throughout: the runs the drain found busy
    // are finished by the old worker before the new version starts, and the orders that came in
    // during the drain are packed by the new worker once the drain ends.
    [Test]
    public async Task Release()
    {
        var documents = await PersistedDocuments.Read().ConfigureAwait(false);
        var recording = await ReleaseTake.Record(documents).ConfigureAwait(false);
        ReleaseChecks.Check(recording);
        await Print(
                "release-recordings.json",
                new JsonObject
                {
                    ["recorder"] =
                        "Trax.Samples/book/ShopfrontRecordings (ReleaseTake.cs), run with trax-test book-recordings",
                    ["release"] = recording,
                }
            )
            .ConfigureAwait(false);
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
