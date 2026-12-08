using System.Text.Json;
using Trax.Core.Extensions;

namespace Trax.Samples.Templates.Tests.Utils;

/// <summary>
/// The templates the package ships, read from each <c>templates/content/*/.template.config/template.json</c>, so a
/// test that runs every template runs one added later without anyone listing it.
/// </summary>
internal static class TemplateShortNames
{
    /// <summary>Every template's <c>shortName</c>, sorted.</summary>
    public static async IAsyncEnumerable<string> All()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Trax.Samples.slnx")))
            dir = dir.Parent;
        var content = Path.Combine(dir.NotNull().FullName, "templates", "content");
        var names = new List<string>();
        foreach (var template in Directory.GetDirectories(content))
        {
            var path = Path.Combine(template, ".template.config", "template.json");
            if (!File.Exists(path))
                continue;
            var stream = File.OpenRead(path);
            await using (stream.ConfigureAwait(false))
            {
                using var json = await JsonDocument.ParseAsync(stream).ConfigureAwait(false);
                names.Add(json.RootElement.GetProperty("shortName").GetString().NotNull());
            }
        }
        if (names.Count == 0)
            throw new InvalidOperationException($"No template.json under {content}.");
        foreach (var name in names.Order(StringComparer.Ordinal))
            yield return name;
    }
}
