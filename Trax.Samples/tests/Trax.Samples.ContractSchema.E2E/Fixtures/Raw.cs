using System.Net.Http.Json;
using System.Text.Json;

namespace Trax.Samples.ContractSchema.E2E.Fixtures;

/// <summary>Plain HTTP against the contract, for what a typed client would not send.</summary>
public static class Raw
{
    public static async Task<JsonElement> PostAsync(
        WidgetsFactory widgets,
        string query,
        string? apiKey
    )
    {
        using var http = new HttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, widgets.Tracker)
        {
            Content = JsonContent.Create(new { query }),
        };
        if (apiKey is not null)
            request.Headers.Add("X-Api-Key", apiKey);
        using var response = await http.SendAsync(request, CancellationToken.None)
            .ConfigureAwait(false);
        var text = await response
            .Content.ReadAsStringAsync(CancellationToken.None)
            .ConfigureAwait(false);
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    public static string? FirstCode(JsonElement answer) =>
        answer.TryGetProperty("errors", out var errors)
        && errors[0].TryGetProperty("extensions", out var extensions)
        && extensions.TryGetProperty("code", out var code)
            ? code.GetString()
            : null;
}
