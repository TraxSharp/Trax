using System.Net;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using AwesomeAssertions;
using Trax.Samples.ContractSchema.E2E.Fixtures;
using Trax.Samples.ContractSchema.Widgets.Auth;

namespace Trax.Samples.ContractSchema.E2E;

/// <summary>
/// The trax schema's protections hold on Tracker's contract too: the operation cap, POST only,
/// socket origins, and the error filter, which shows a caller a train's own message and nothing more.
/// </summary>
[TestFixture]
[NonParallelizable]
public class TrackerProtectionTests
{
    private WidgetsFactory? _host;

    private WidgetsFactory Widgets => _host ??= new WidgetsFactory();

    [TearDown]
    public async Task Stop()
    {
        if (_host is not null)
            await _host.DisposeAsync().ConfigureAwait(false);
        _host = null;
    }

    [Test]
    public async Task More_operations_than_the_cap_are_refused()
    {
        var aliases = Enumerable
            .Range(0, 51)
            .Select(i =>
                "s"
                + i.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + ": server { name }"
            );

        var answer = await Raw.PostAsync(
            Widgets,
            "{ " + string.Join(' ', aliases) + " }",
            apiKey: null
        );

        answer
            .TryGetProperty("data", out var data)
            .Should()
            .BeFalse("the request is refused before anything runs: " + data);
    }

    [Test]
    public async Task A_GET_is_refused()
    {
        using var http = new HttpClient();
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            new Uri(Widgets.Tracker + "?query=%7Bserver%7Bname%7D%7D")
        );
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Add("GraphQL-preflight", "1");

        using var response = await http.SendAsync(request, CancellationToken.None)
            .ConfigureAwait(false);

        (await response.Content.ReadAsStringAsync(CancellationToken.None).ConfigureAwait(false))
            .Should()
            .NotContain("Widgets", "GraphQL is served over POST only");
    }

    [Test]
    public async Task A_socket_from_a_foreign_origin_is_refused()
    {
        using var socket = new ClientWebSocket();
        socket.Options.AddSubProtocol("graphql-transport-ws");
        socket.Options.SetRequestHeader("Origin", "https://unlisted.example");
        socket.Options.CollectHttpResponseDetails = true;

        var connect = () =>
            socket.ConnectAsync(
                new UriBuilder(Widgets.Tracker) { Scheme = "ws" }.Uri,
                CancellationToken.None
            );

        await connect.Should().ThrowAsync<WebSocketException>();
        socket.HttpStatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Test]
    public async Task A_refused_join_shows_the_trains_own_message_and_nothing_more()
    {
        var answer = await Raw.PostAsync(
            Widgets,
            """mutation { joinSession(input: { idempotencyKey: "kim-nowhere", session: "s404" }) { id } }""",
            DemoKeys.KimKey
        );

        Raw.FirstCode(answer).Should().Be("TRAX_TRAIN_ERROR", answer.GetRawText());
        answer
            .GetProperty("errors")[0]
            .GetProperty("message")
            .GetString()
            .Should()
            .Be(
                "There is no session by that id.",
                "only a TrainException's own message reaches the caller"
            );
    }
}
