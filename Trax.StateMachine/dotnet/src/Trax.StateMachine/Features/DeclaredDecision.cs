using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Trax.StateMachine.Features;

/// <summary>
/// A decision declared in a lexicon and made by a machine's state: the question, the kind of answer, the one context
/// field it judges (<see cref="About"/>), its options or levels with their descriptions and bars, the bar for the whole
/// decision, whether it refuses to guess, the floor its recorded accuracy is held to, and the key of the decider that
/// answers it. The glossary keys it by name; the host file carries it, with its name, on the invoke of the state that
/// decides, which runs the library train <see cref="Train"/>.
/// </summary>
internal sealed partial record DeclaredDecision(
    string Name,
    string Question,
    string Kind,
    string About,
    IReadOnlyList<DeclaredOption> Options,
    double? AtLeast,
    bool RefusesToGuess,
    double? EvalAtLeast,
    string Decider
)
{
    /// <summary>The library train a state that decides runs, by its full name.</summary>
    internal const string Train = "Trax.StateMachine.Persistence.Decisions.IDecideTrain";

    /// <summary>The train's one input field: the value of the judged context field.</summary>
    internal const string AboutInput = "about";

    /// <summary>The output field holding the answer taken, or null when the decider was unsure.</summary>
    internal const string Choice = "choice";

    /// <summary>The output field holding the confidence in the answer, from 0 to 1.</summary>
    internal const string Confidence = "confidence";

    /// <summary>The decider a decision that names none is answered by.</summary>
    internal const string DefaultDecider = "default";

    internal const string ChoiceKind = "choice";
    internal const string YesNoKind = "yesNo";
    internal const string ScoreKind = "score";

    /// <summary>The longest question or description, in characters.</summary>
    internal const int MaxText = 1000;

    /// <summary>The most options or levels a decision has.</summary>
    internal const int MaxOptions = 64;

    /// <summary>The train's output, as an invoke's <c>output</c> writes it: the answer taken and its confidence.</summary>
    internal static JsonArray Output() =>
        [
            new JsonObject
            {
                ["name"] = Choice,
                ["type"] = "string",
                ["nullable"] = true,
                ["constraints"] = new JsonArray(),
            },
            new JsonObject
            {
                ["name"] = Confidence,
                ["type"] = "number",
                ["nullable"] = false,
                ["constraints"] = new JsonArray(),
            },
        ];

    /// <summary>What an in-memory run answers an outcome with: the answer it takes, or null for unsure.</summary>
    internal static JsonObject Example(string? answer) =>
        new() { [Choice] = answer, [Confidence] = answer is null ? 0d : 1d };

    /// <summary>
    /// Reads a decision. <paramref name="name"/> is its key in the glossary; null when the object carries its own
    /// <c>name</c>, as the host file's does.
    /// </summary>
    internal static DeclaredDecision Read(At at, JsonObject decision, string? name)
    {
        string[] keys =
        [
            "question",
            "kind",
            "about",
            "options",
            "atLeast",
            "refusesToGuess",
            "eval",
            "decider",
        ];
        at.Closed(decision, name is null ? ["name", .. keys] : keys);
        name ??= Names.MachineIdAt(at["name"], at.Required(decision, "name"));
        var question = at["question"].Text(at.Required(decision, "question"), 1, MaxText);
        NoUrl(at["question"], question);
        var kind = at["kind"]
            .OneOf(at.Required(decision, "kind"), ChoiceKind, YesNoKind, ScoreKind);
        var about = Names.FieldNameAt(at["about"], at.Required(decision, "about"));
        var options = ReadOptions(at["options"], at.Required(decision, "options"), kind);
        double? atLeast = decision.ContainsKey("atLeast")
            ? Bar(at["atLeast"], decision["atLeast"])
            : null;
        var refuses = decision.ContainsKey("refusesToGuess");
        if (refuses)
            at["refusesToGuess"].True(decision["refusesToGuess"]);
        double? eval = null;
        if (decision.ContainsKey("eval"))
        {
            var e = at["eval"].Object(decision["eval"]);
            at["eval"].Closed(e, "atLeast");
            eval = Bar(at["eval"]["atLeast"], at["eval"].Required(e, "atLeast"));
        }
        var decider = Names.MachineIdAt(at["decider"], at.Required(decision, "decider"));
        return new DeclaredDecision(
            name,
            question,
            kind,
            about,
            options,
            atLeast,
            refuses,
            eval,
            decider
        );
    }

    private static List<DeclaredOption> ReadOptions(At at, JsonNode? node, string kind)
    {
        var list = at.Array(node, 2);
        if (list.Count > MaxOptions)
            throw at.Fail(
                string.Create(CultureInfo.InvariantCulture, $"must hold at most {MaxOptions}.")
            );
        var options = new List<DeclaredOption>(list.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < list.Count; i++)
        {
            var o = at[i];
            var option = o.Object(list[i]);
            o.Closed(option, "name", "description", "atLeast", "costly");
            var name = Names.MemberAt(o["name"], o.Required(option, "name"));
            if (!seen.Add(name))
                throw o["name"].Fail($"repeats '{name}'.");
            string? description = null;
            if (option.ContainsKey("description"))
            {
                description = o["description"].Text(option["description"], 1, MaxText);
                NoUrl(o["description"], description);
            }
            else if (!string.Equals(kind, YesNoKind, StringComparison.Ordinal))
                throw o.Fail("must have 'description': the decider judges by it, not by the name.");
            double? bar = option.ContainsKey("atLeast")
                ? Bar(o["atLeast"], option["atLeast"])
                : null;
            var costly = option.ContainsKey("costly");
            if (costly)
                o["costly"].True(option["costly"]);
            options.Add(new DeclaredOption(name, description, bar, costly));
        }
        if (
            string.Equals(kind, YesNoKind, StringComparison.Ordinal)
            && (
                options.Count != 2
                || !string.Equals(options[0].Name, "Yes", StringComparison.Ordinal)
                || !string.Equals(options[1].Name, "No", StringComparison.Ordinal)
            )
        )
            throw at.Fail("must be Yes, then No, for a yes or no decision.");
        return options;
    }

    private static double Bar(At at, JsonNode? node)
    {
        var bar = at.Number(node);
        if (bar is < 0 or > 1)
            throw at.Fail("must be from 0 to 1.");
        return bar;
    }

    /// <summary>
    /// Refuses a URL in a decision's words. Where a decider sends what it judges is never the lexicon's to say, and
    /// the words reach a model, so none of them may name a place to go.
    /// </summary>
    internal static void NoUrl(At at, string text)
    {
        if (HasUrl(text))
            throw at.Fail(
                "holds a URL. A decision's words reach the decider, and where it sends them is never the lexicon's to say."
            );
    }

    /// <summary>Whether <paramref name="text"/> holds anything a reader or a model could take for a URL.</summary>
    internal static bool HasUrl(string text) => Url.IsMatch(text);

    [GeneratedRegex(
        @"[a-z][a-z0-9+.\-]*://|(^|[^a-z0-9])www\.|(^|[^a-z0-9])(mailto|javascript):",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex Url { get; }

    /// <summary>The decision as the formats write it, keys in the schemas' order; with its name for the host file.</summary>
    internal JsonObject ToJson(bool named)
    {
        var json = new JsonObject();
        if (named)
            json["name"] = Name;
        json["question"] = Question;
        json["kind"] = Kind;
        json["about"] = About;
        var options = new JsonArray();
        foreach (var option in Options)
        {
            var o = new JsonObject { ["name"] = option.Name };
            if (option.Description is not null)
                o["description"] = option.Description;
            if (option.AtLeast is { } bar)
                o["atLeast"] = bar;
            if (option.Costly)
                o["costly"] = true;
            options.Add(o);
        }
        json["options"] = options;
        if (AtLeast is { } atLeast)
            json["atLeast"] = atLeast;
        if (RefusesToGuess)
            json["refusesToGuess"] = true;
        if (EvalAtLeast is { } eval)
            json["eval"] = new JsonObject { ["atLeast"] = eval };
        json["decider"] = Decider;
        return json;
    }
}
