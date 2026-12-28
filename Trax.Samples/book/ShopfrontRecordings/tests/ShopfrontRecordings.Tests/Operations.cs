using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;

namespace ShopfrontRecordings;

// What a member of staff does in the operations console, sent the way the console sends it: each
// document by the id the hub registered it under, read from the console page's own config.
internal sealed class Operations : IDisposable
{
    private readonly Storefront _staff;
    private readonly IReadOnlyDictionary<string, string> _ids;

    private Operations(Storefront staff, IReadOnlyDictionary<string, string> ids)
    {
        _staff = staff;
        _ids = ids;
    }

    public static async Task<Operations> SignIn(TestServer hub, string user)
    {
        using var http = hub.CreateClient();
        var page = await http.GetStringAsync(new Uri("/trax/dashboard/", UriKind.Relative))
            .ConfigureAwait(false);
        using var json = JsonDocument.Parse(WebUtility.HtmlDecode(ConfigOf(page)));
        var ids = json
            .RootElement.GetProperty("documents")
            .EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.GetString() ?? "", StringComparer.Ordinal);
        var staff = await Storefront.SignIn(hub, user, staff: true).ConfigureAwait(false);
        return new Operations(staff, ids);
    }

    public Task<JsonElement> Executions(string trainName) =>
        Send("Executions", new { take = 10, trainName }, "executions");

    public Task<JsonElement> RunGraph(long metadataId) =>
        Send("RunGraph", new { metadataId }, "runGraph");

    public Task<JsonElement> ExecutionDetail(long id) =>
        Send("ExecutionDetail", new { id }, "executionDetail");

    public Task<JsonElement> JunctionRuns(long metadataId) =>
        Send("JunctionRuns", new { metadataId, take = 100 }, "junctionRuns");

    public Task<JsonElement> Decisions(long metadataId) =>
        Send("Decisions", new { metadataId, take = 100 }, "decisions");

    public Task<JsonElement> Resume(long id) =>
        Send("ResumeExecution", new { id }, "resumeExecution");

    public void Dispose() => _staff.Dispose();

    private async Task<JsonElement> Send(string name, object variables, string field)
    {
        if (!_ids.TryGetValue(name, out var id))
            throw new InvalidOperationException($"The hub registered no console {name}.");
        var answer = await _staff.Send(id, variables).ConfigureAwait(false);
        if (answer.TryGetProperty("errors", out var errors))
            throw new InvalidOperationException($"{name}: {errors.GetRawText()}");
        return answer.GetProperty("data").GetProperty("operations").GetProperty(field);
    }

    // The content of the page's <meta name="trax-dashboard-config">, still HTML-encoded.
    private static string ConfigOf(string page)
    {
        const string Tag = "<meta name=\"trax-dashboard-config\" content=\"";
        var start = page.IndexOf(Tag, StringComparison.Ordinal);
        var end = start < 0 ? -1 : page.IndexOf('"', start + Tag.Length);
        return end < 0
            ? throw new InvalidOperationException("The console page carries no config.")
            : page[(start + Tag.Length)..end];
    }
}
