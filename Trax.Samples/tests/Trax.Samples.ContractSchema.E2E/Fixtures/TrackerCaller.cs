using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Trax.Client;

namespace Trax.Samples.ContractSchema.E2E.Fixtures;

/// <summary>Tracker's client as one caller: queries over HTTP with their key, the push over a socket.</summary>
public sealed class TrackerCaller : IDisposable
{
    private readonly HttpClient _http;

    public TrackerCaller(WidgetsFactory widgets, string? apiKey, int maxResubscribeAttempts = 2)
    {
        _http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false });
        if (apiKey is not null)
            _http.DefaultRequestHeaders.Add("X-Api-Key", apiKey);
        _http.DefaultRequestHeaders.Accept.Add(
            new MediaTypeWithQualityHeaderValue("application/json")
        );
        var socket = new GraphQLSubscriptionSocket(
            new GraphQLSubscriptionSocketOptions
            {
                Endpoint = new UriBuilder(widgets.Tracker) { Scheme = "ws" }.Uri,
                AllowInsecureTransport = true,
                ConnectionParams = _ =>
                    ValueTask.FromResult<JsonObject?>(
                        apiKey is null ? null : new JsonObject { ["apiKey"] = apiKey }
                    ),
            }
        );
        Client = new TraxClient(
            new TraxHttpTransport(
                new TraxHttpTransportOptions
                {
                    Http = _http,
                    Endpoint = widgets.Tracker,
                    AllowInsecureTransport = true,
                    Socket = socket,
                }
            ),
            new TraxClientOptions
            {
                MaxResubscribeAttempts = maxResubscribeAttempts,
                ResubscribeDelays = [TimeSpan.FromMilliseconds(50)],
            }
        );
    }

    public TraxClient Client { get; }

    public void Dispose() => _http.Dispose();
}
