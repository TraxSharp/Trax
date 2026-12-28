using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Shopfront.Auth;

namespace ShopfrontRecordings;

// One screen of the storefront, signed in as its customer the way the storefront signs in: a
// Development token from the hub's /dev/token. Staff and the support agent sign in the same way,
// with their own role. Every request is a persisted id and its variables.
internal sealed class Storefront : IDisposable
{
    private readonly HttpClient _http;

    private Storefront(HttpClient http, string token)
    {
        _http = http;
        Token = token;
    }

    public string Token { get; }

    public static Task<Storefront> SignIn(TestServer hub, string user, bool staff = false) =>
        SignIn(hub.CreateClient(), user, staff ? Roles.Staff : Roles.Customer);

    public static Task<Storefront> SignIn(TestServer hub, string user, string role) =>
        SignIn(hub.CreateClient(), user, role);

    // The same, on a hub running as a process of its own: the client is the screen's, kept and
    // disposed with it.
    public static Task<Storefront> SignIn(HttpClient http, string user, bool staff = false) =>
        SignIn(http, user, staff ? Roles.Staff : Roles.Customer);

    public static async Task<Storefront> SignIn(HttpClient http, string user, string role)
    {
        using var minted = await http.PostAsJsonAsync(
                new Uri("/dev/token", UriKind.Relative),
                new { name = user, roles = new[] { role } }
            )
            .ConfigureAwait(false);
        minted.EnsureSuccessStatusCode();
        var token =
            (await minted.Content.ReadFromJsonAsync<JsonElement>().ConfigureAwait(false))
                .GetProperty("token")
                .GetString()
            ?? throw new InvalidOperationException("The hub minted no token.");
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return new Storefront(http, token);
    }

    // The whole answer, data and errors.
    public async Task<JsonElement> Send(string id, object variables)
    {
        using var response = await _http
            .PostAsJsonAsync(new Uri("/trax/graphql", UriKind.Relative), new { id, variables })
            .ConfigureAwait(false);
        var answer = await response.Content.ReadFromJsonAsync<JsonElement>().ConfigureAwait(false);
        return answer.ValueKind == JsonValueKind.Undefined
            ? throw new InvalidOperationException(
                $"The hub answered {response.StatusCode} with no body."
            )
            : answer;
    }

    public void Dispose() => _http.Dispose();
}
