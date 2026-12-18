using System.Net.Http.Json;
using System.Text.Json;

namespace Trax.Api.GraphQL.Testing.Tests.Hub;

/// <summary>The test hub's one query: who called it.</summary>
internal static class CallerQuery
{
    public const string Document = "{ discover { caller(input: { note: \"n\" }) { id } } }";

    // The id the hub answered, or null when it answered none.
    public static async Task<string?> AskAsync(HttpClient client)
    {
        using var response = await client
            .PostAsJsonAsync("/trax/graphql", new { query = Document })
            .ConfigureAwait(false);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>().ConfigureAwait(false);
        return IdIn(body);
    }

    public static string? IdIn(JsonElement data) =>
        data.TryGetProperty("data", out var inner) ? IdIn(inner)
        : data.TryGetProperty("discover", out var discover)
        && discover.ValueKind == JsonValueKind.Object
        && discover.TryGetProperty("caller", out var caller)
        && caller.ValueKind == JsonValueKind.Object
            ? caller.GetProperty("id").GetString()
        : null;
}
