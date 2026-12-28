using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;

namespace Trax.Docs.Snippets.Tests.Tests;

/// <summary>
/// The quick start, run as a reader runs it. Its <c>Program.cs</c> and train are compiled from the
/// page's fences, its machines derived from the page's features as <c>trax machine from-gherkin</c>
/// derives them, and the host started in this process on the page's SQLite file, in Development,
/// on a loopback port. The test then sends the requests the page's <c>curl</c> commands send, in
/// the page's order, and compares each answer with the JSON the page prints, ids masked. The
/// second stage restarts on the same file with the train, as step 7 does, and waits for the
/// scheduler to run it.
/// </summary>
[TestFixture]
public partial class QuickStartHostTests
{
    private const string Served = "4. Serve it";
    private const string Moves = "5. Send it moves";
    private const string Train = "6. Add the train that checks the return";
    private const string Watch = "7. Watch the train move the return";

    [GeneratedRegex(
        "[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}",
        RegexOptions.None,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex Uuid { get; }

    private static string Database => Path.Combine(Directory.GetCurrentDirectory(), "returns.db");

    [SetUp]
    [TearDown]
    public void RemoveTheDatabase()
    {
        foreach (var file in new[] { Database, Database + "-wal", Database + "-shm" })
            File.Delete(file);
        var machines = Path.Combine(AppContext.BaseDirectory, "machines");
        if (Directory.Exists(machines))
            Directory.Delete(machines, recursive: true);
    }

    [Test]
    public async Task TheQuickStart_AnswersAsThePagePrints()
    {
        var fences = await QuickStartPage.FencesAsync().ConfigureAwait(false);
        var firstId = await RunStageAsync(fences, Served, "served", StageOneAsync)
            .ConfigureAwait(false);
        await RunStageAsync(fences, Train, "train", c => StageTwoAsync(c, fences, firstId))
            .ConfigureAwait(false);
    }

    private static async Task<T> RunStageAsync<T>(
        IReadOnlyList<QuickStartPage.Shown> fences,
        string section,
        string group,
        Func<PageClient, Task<T>> requests
    )
    {
        var derivation = QuickStartPage.Derive(
            $"{QuickStartPage.Page}, section '{section}'",
            QuickStartPage.FeaturesThrough(fences, section)
        );
        await QuickStartPage
            .WriteMachinesAsync(Path.Combine(AppContext.BaseDirectory, "machines"), derivation)
            .ConfigureAwait(false);

        var unit = SnippetUnit
            .Own(
                Fences.In(
                    QuickStartPage.Page,
                    await File.ReadAllTextAsync(RepoRoot.Combine(QuickStartPage.Page))
                        .ConfigureAwait(false)
                )
            )
            .Single(u => string.Equals(u.Group, group, StringComparison.Ordinal));
        var assembly = Path.Combine(AppContext.BaseDirectory, $"QuickStart.{group}.dll");
        await SnippetCompiler
            .EmitAsync(unit, $"QuickStart.{group}", assembly)
            .ConfigureAwait(false);

        var url = new Uri("http://127.0.0.1:" + FreePort().ToString(CultureInfo.InvariantCulture));
        var host = await SnippetHost
            .StartAsync(assembly, "--urls", url.ToString(), "--environment", "Development")
            .ConfigureAwait(false);
        await using (host.ConfigureAwait(false))
        {
            using var http = new HttpClient { BaseAddress = url };
            return await requests(new PageClient(http)).ConfigureAwait(false);
        }
    }

    // Step 5: start, the refused send, describe, the accepted send; then the two refusals the
    // page names in words.
    private static async Task<string> StageOneAsync(PageClient client)
    {
        var fences = await QuickStartPage.FencesAsync().ConfigureAwait(false);
        var printed = QuickStartPage.PrintedJson(fences, Moves);
        printed.Should().HaveCount(4, $"{Moves} prints four answers");

        await client.SignInAsync("ada").ConfigureAwait(false);
        var start = await client.StartAsync("r-1").ConfigureAwait(false);
        Same(start, printed[0], "start");
        var id = Id(start, "start");

        Same(
            await client.SendAsync(id, "send(id: $id, requestId: \"r-2\")").ConfigureAwait(false),
            printed[1],
            "send with no reason"
        );
        Same(
            await client.SendAsync(id, Describe("A-1001", "r-3")).ConfigureAwait(false),
            printed[2],
            "describe"
        );
        Same(
            await client.SendAsync(id, "send(id: $id, requestId: \"r-4\")").ConfigureAwait(false),
            printed[3],
            "send"
        );

        // "Sign in as someone else and send Ada's return, and the answer is NOT_FOUND."
        await client.SignInAsync("grace").ConfigureAwait(false);
        var other = await client
            .SendAsync(id, "send(id: $id, requestId: \"g-1\")")
            .ConfigureAwait(false);
        Problem(other, "send").Should().Be("NOT_FOUND", other.ToJsonString());

        // "A caller with no token is refused before anything runs."
        client.SignOut();
        var anonymous = await client
            .SendAsync(id, "send(id: $id, requestId: \"x-1\")")
            .ConfigureAwait(false);
        anonymous["errors"].Should().NotBeNull(anonymous.ToJsonString());
        return id;
    }

    // Step 7: a new token, a new return sent for A-1001, and the train's outcome; then A-9999.
    private static async Task<bool> StageTwoAsync(
        PageClient client,
        IReadOnlyList<QuickStartPage.Shown> fences,
        string firstId
    )
    {
        var printed = QuickStartPage.PrintedJson(fences, Watch);
        printed.Should().HaveCount(1, $"{Watch} prints one answer");
        await client.SignInAsync("ada").ConfigureAwait(false);

        // "A request the server has seen before answers as it did the first time."
        Id(await client.StartAsync("r-1").ConfigureAwait(false), "start").Should().Be(firstId);

        var id = Id(await client.StartAsync("r-5").ConfigureAwait(false), "start");
        await client.SendAsync(id, Describe("A-1001", "r-6")).ConfigureAwait(false);
        var sent = await client
            .SendAsync(id, "send(id: $id, requestId: \"r-7\")")
            .ConfigureAwait(false);
        State(sent, "send").Should().Be("Checking", sent.ToJsonString());
        Same(await client.SettledAsync(id).ConfigureAwait(false), printed[0], "get");

        // "A return for order A-9999 ends Refused."
        var refused = Id(await client.StartAsync("r-8").ConfigureAwait(false), "start");
        await client.SendAsync(refused, Describe("A-9999", "r-9")).ConfigureAwait(false);
        await client.SendAsync(refused, "send(id: $id, requestId: \"r-10\")").ConfigureAwait(false);
        State(await client.SettledAsync(refused).ConfigureAwait(false), "get")
            .Should()
            .Be("Refused");
        return true;
    }

    private static string Describe(string order, string requestId) =>
        $"describe(id: $id, input: {{ orderId: \"{order}\", reason: \"It arrived broken\" }}, requestId: \"{requestId}\")";

    private static void Same(JsonNode actual, JsonNode printed, string what) =>
        JsonNode
            .DeepEquals(Masked(actual), Masked(printed))
            .Should()
            .BeTrue(
                $"{what}: the host answered {actual.ToJsonString()}, the page prints {printed.ToJsonString()}"
            );

    private static JsonNode? Masked(JsonNode node) =>
        JsonNode.Parse(Uuid.Replace(node.ToJsonString(), "<id>"));

    private static JsonNode? Field(JsonNode answer, string operation) =>
        answer["data"]?["machines"]?["orderReturn"]?[operation];

    private static string Id(JsonNode answer, string operation) =>
        Field(answer, operation)?["id"]?.GetValue<string>()
        ?? throw new InvalidOperationException(answer.ToJsonString());

    private static string? State(JsonNode answer, string operation) =>
        Field(answer, operation)?["state"]?.GetValue<string>();

    private static string? Problem(JsonNode answer, string operation) =>
        Field(answer, operation)?["problem"]?["code"]?.GetValue<string>();

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    /// <summary>The page's <c>curl</c> commands, as the bodies they send.</summary>
    private sealed class PageClient(HttpClient http)
    {
        private const string GraphQL = "/trax/graphql";

        public async Task SignInAsync(string name)
        {
            using var body = Json($$"""{"name":"{{name}}","roles":["Customer"]}""");
            using var response = await http.PostAsync(new Uri("/dev/token", UriKind.Relative), body)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var token = JsonNode
                .Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false))
                ?["token"]?.GetValue<string>();
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer",
                token
            );
        }

        public void SignOut() => http.DefaultRequestHeaders.Authorization = null;

        public Task<JsonNode> StartAsync(string requestId) =>
            PostAsync(
                new JsonObject
                {
                    ["query"] =
                        $"mutation {{ machines {{ orderReturn {{ start(requestId: \"{requestId}\") {{ id state }} }} }} }}",
                }
            );

        public Task<JsonNode> SendAsync(string id, string operation) =>
            PostAsync(
                new JsonObject
                {
                    ["query"] =
                        $"mutation($id: UUID!) {{ machines {{ orderReturn {{ {operation} {{ state problem {{ code message }} }} }} }} }}",
                    ["variables"] = new JsonObject { ["id"] = id },
                }
            );

        public Task<JsonNode> GetAsync(string id) =>
            PostAsync(
                new JsonObject
                {
                    ["query"] =
                        "query($id: UUID!) { machines { orderReturn { get(id: $id) { state } } } }",
                    ["variables"] = new JsonObject { ["id"] = id },
                }
            );

        // "A moment later": the scheduler's workers run the train and its outcome moves the return.
        public async Task<JsonNode> SettledAsync(string id)
        {
            for (var attempt = 0; attempt < 240; attempt++)
            {
                var answer = await GetAsync(id).ConfigureAwait(false);
                if (!string.Equals(State(answer, "get"), "Checking", StringComparison.Ordinal))
                    return answer;
                // determinism: polls the server's answer, as a reader asks again; the loop is the ceiling.
                await Task.Delay(TimeSpan.FromMilliseconds(250), TimeProvider.System)
                    .ConfigureAwait(false);
            }
            throw new TimeoutException($"The return {id} was still Checking after a minute.");
        }

        private async Task<JsonNode> PostAsync(JsonObject request)
        {
            using var body = Json(request.ToJsonString());
            using var response = await http.PostAsync(new Uri(GraphQL, UriKind.Relative), body)
                .ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            return JsonNode.Parse(text) ?? throw new FormatException(text);
        }

        private static StringContent Json(string text) =>
            new(text, Encoding.UTF8, "application/json");
    }
}
