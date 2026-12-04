using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Trax.Client;
using Trax.Samples.ContractSchema.E2E.Ollo.Client;

namespace Trax.Samples.ContractSchema.E2E.Ollo;

/// <summary>
/// Ollo's side, as one signed-in person: the client <c>trax client --schema</c> wrote from the
/// same file, sending the token as <c>Authorization: Bearer</c> on HTTP and as
/// <c>{ "authorization": "Bearer …" }</c> in the socket's <c>connection_init</c>, as the file says.
/// </summary>
internal sealed class OlloCallerClient : IDisposable
{
    private readonly HttpClient _http;

    public OlloCallerClient(OlloHost host, string? login)
    {
        var bearer = login is null ? null : "Bearer " + OlloHost.TokenFor(login);
        _http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false });
        if (bearer is not null)
            _http.DefaultRequestHeaders.Authorization = AuthenticationHeaderValue.Parse(bearer);
        var socket = new GraphQLSubscriptionSocket(
            new GraphQLSubscriptionSocketOptions
            {
                Endpoint = new UriBuilder(host.Endpoint) { Scheme = "ws" }.Uri,
                AllowInsecureTransport = true,
                ConnectionParams = _ =>
                    ValueTask.FromResult<JsonObject?>(
                        bearer is null ? null : new JsonObject { ["authorization"] = bearer }
                    ),
            }
        );
        Ollo = new OlloClient(
            new TraxClient(
                new TraxHttpTransport(
                    new TraxHttpTransportOptions
                    {
                        Http = _http,
                        Endpoint = host.Endpoint,
                        AllowInsecureTransport = true,
                        Socket = socket,
                    }
                ),
                new TraxClientOptions
                {
                    MaxResubscribeAttempts = 0,
                    ResubscribeDelays = [TimeSpan.FromMilliseconds(50)],
                }
            )
        );
    }

    public IOlloClient Ollo { get; }

    public void Dispose() => _http.Dispose();
}
