using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Trax.Core.Extensions;

namespace Trax.Cli.Machines.Decisions;

/// <summary>
/// The answers a live decider gave a feature file's labelled cases, kept beside it as <c>&lt;name&gt;.answers</c>
/// (<c>refunds.feature</c>, <c>refunds.answers</c>). Only <c>trax machine eval</c> writes it, and only the CLI reads
/// it: a host never does, so a recorded answer is never a replay source.
/// </summary>
/// <remarks>
/// It holds no text: the judged text is in the feature already, so each entry keeps its SHA-256 instead, unkeyed, so a
/// check needs no secret. It holds no words from the decider either, only the option, the confidence and the
/// probabilities.
/// </remarks>
internal static class AnswersFile
{
    internal const string Extension = ".answers";
    internal const int Version = 1;

    private static readonly JsonSerializerOptions Indented = new()
    {
        WriteIndented = true,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    /// <summary>The answers file of a feature file, both relative to the features directory.</summary>
    internal static string For(string feature) =>
        Path.ChangeExtension(feature, extension: null) + Extension;

    /// <summary>Every answers file under the features directory, relative to it and '/'-separated, sorted.</summary>
    internal static List<string> Under(string featuresDir) =>
        Directory
            .EnumerateFiles(featuresDir, "*" + Extension, SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(featuresDir, p).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)
            .ToList();

    /// <summary>The file's text for these entries, in key order.</summary>
    internal static string Write(IEnumerable<AnswerEntry> entries)
    {
        var answers = new JsonArray();
        foreach (
            var entry in entries
                .OrderBy(e => e.Key.Scenario, StringComparer.Ordinal)
                .ThenBy(e => e.Key.Row, StringComparer.Ordinal)
                .ThenBy(e => e.Key.Decision, StringComparer.Ordinal)
                .ThenBy(e => e.Key.Occurrence)
        )
        {
            var o = new JsonObject
            {
                ["decision"] = entry.Key.Decision,
                ["scenario"] = entry.Key.Scenario,
            };
            if (entry.Key.Row is { } row)
                o["row"] = row;
            o["occurrence"] = entry.Key.Occurrence;
            o["line"] = entry.Line;
            o["fingerprint"] = entry.Fingerprint;
            o["decider"] = entry.Decider;
            o["model"] = entry.Model;
            o["textSha256"] = entry.Text;
            if (entry.Answer is { } answer)
            {
                var a = new JsonObject
                {
                    ["choice"] = answer.Choice,
                    ["confidence"] = answer.Confidence,
                };
                if (answer.Score is { } score)
                    a["score"] = score;
                if (answer.Probabilities is { } probabilities)
                    a["probabilities"] = new JsonObject(
                        probabilities
                            .OrderBy(p => p.Key, StringComparer.Ordinal)
                            .Select(p => KeyValuePair.Create(p.Key, (JsonNode?)p.Value))
                    );
                o["answer"] = a;
            }
            else
            {
                o["answer"] = null;
                o["failed"] = entry.Failed;
            }
            answers.Add(o);
        }
        var document = new JsonObject { ["version"] = Version, ["answers"] = answers };
        return document.ToJsonString(Indented).Replace("\r\n", "\n", StringComparison.Ordinal)
            + "\n";
    }

    /// <summary>The entries of the answers file at <paramref name="path"/>, for the feature file it sits beside.</summary>
    /// <exception cref="FeatureMachinesException">The file is not an answers file.</exception>
    internal static async Task<List<AnswerEntry>> ReadAsync(string path, string feature)
    {
        var text = await File.ReadAllTextAsync(path, Encoding.UTF8).ConfigureAwait(false);
        try
        {
            var document = JsonNode.Parse(text)?.AsObject() ?? throw Bad(path, "it is empty");
            if (document["version"]?.GetValue<int>() != Version)
                throw Bad(
                    path,
                    string.Create(CultureInfo.InvariantCulture, $"its version is not {Version}")
                );
            return (document["answers"]?.AsArray() ?? throw Bad(path, "it has no answers"))
                .Select(node =>
                    Entry(node?.AsObject() ?? throw Bad(path, "an answer is null"), path, feature)
                )
                .ToList();
        }
        catch (Exception ex)
            when (ex is JsonException or InvalidOperationException or FormatException)
        {
            throw Bad(path, ex.Message);
        }
    }

    private static AnswerEntry Entry(JsonObject o, string path, string feature)
    {
        var choice = o["answer"] is JsonObject a ? Choice(a, path) : null;
        return new AnswerEntry(
            new AnswerKey(
                Required(o, "decision", path),
                feature,
                Required(o, "scenario", path),
                o["row"]?.GetValue<string>(),
                o["occurrence"]?.GetValue<int>() ?? throw Bad(path, "an answer has no occurrence")
            ),
            o["line"]?.GetValue<long>() ?? 0,
            Required(o, "fingerprint", path),
            Required(o, "decider", path),
            Required(o, "model", path),
            Required(o, "textSha256", path),
            choice,
            choice is null ? Required(o, "failed", path) : null
        );
    }

    private static RecordedChoice Choice(JsonObject a, string path) =>
        new(
            Required(a, "choice", path),
            a["confidence"]?.GetValue<double>() ?? throw Bad(path, "an answer has no confidence"),
            (a["probabilities"] as JsonObject)?.ToDictionary(
                p => p.Key,
                p => p.Value.NotNull().GetValue<double>(),
                StringComparer.Ordinal
            ),
            a["score"]?.GetValue<double>()
        );

    private static FeatureMachinesException Bad(string path, string why) =>
        new($"{path} is not an answers file: {why}. Run `trax machine eval` to write it again.");

    private static string Required(JsonObject o, string key, string path) =>
        o[key]?.GetValue<string>() ?? throw Bad(path, $"an answer has no '{key}'");
}
