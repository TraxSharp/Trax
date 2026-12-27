using System.Globalization;
using System.Text.Json.Nodes;
using Trax.Core.Extensions;

namespace ShopfrontRecordings;

// The website's copy of the support agent's recording (Trax.Website/src/data/agent-recordings.json),
// in the shape its player reads: the returns lexicon verbatim and, for each trigger the agent
// sends, the lines that say who may move it; the board's lanes; the three callers; and the moves,
// each with its caption, what was sent and answered, the return as the hub holds it, what Ada and
// Bo see, and the reads the hub has recorded. Nothing in it depends on the clock or on the ids a
// run made, so the same shop records the same file.
internal static class AgentCopy
{
    public const string LexiconFile = "features/returns.lexicon";

    // What each move means. RecordingsTests.Agent checks that the answers are what the captions
    // say before the copy is printed.
    private static readonly IReadOnlyList<(string By, string Operation, string Caption)> Script =
    [
        (
            "Ada",
            "start",
            "Ada starts a return on the storefront and writes to support: the mug she ordered arrived broken."
        ),
        (
            "Sam",
            "describe",
            "Sam, the support agent, fills in Ada's return from her email. The shop's rules let support make this move, so the server makes it and records it as Sam's."
        ),
        (
            "Sam",
            "accept",
            "Sam tries to accept the return too. Only staff may accept one, so the server refuses with FORBIDDEN, records the refusal, and the return stays as it was."
        ),
        (
            "Sam",
            "send",
            "Sam sends the return, which support may do. The server moves it to being checked, and Ada and Bo see it there."
        ),
        (
            "the shop",
            "check",
            "The shop's worker runs the check: the order is Ada's, so the return is accepted and a refund is scheduled."
        ),
    ];

    public static async Task<JsonObject> Build(JsonObject recording)
    {
        var lexicon = await WebsiteCopy.ShopFile("returns.lexicon.txt").ConfigureAwait(false);
        var moves = Moves(recording["moves"].NotNull().AsArray());

        return new JsonObject
        {
            ["sources"] = new JsonObject
            {
                ["lexicon"] = new JsonObject { ["file"] = LexiconFile, ["code"] = lexicon },
            },
            ["rules"] = new JsonObject
            {
                ["describe"] = Rule(lexicon, "Describe"),
                ["send"] = Rule(lexicon, "Send"),
                ["accept"] = Rule(lexicon, "Accept"),
            },
            ["lanes"] = new JsonArray(
                Lane("draft", "Draft", ["Draft"], "Ada and Sam"),
                Lane("checking", "Being checked", ["Checking"], "the shop"),
                Lane("staff", "Staff decide", ["Unchecked", "Refunding"], "Bo"),
                Lane("decided", "Decided", ["Accepted", "Refused", "Declined"], movers: null)
            ),
            ["clients"] = new JsonArray(
                Client("Ada", "Customer", "person"),
                Client("Sam", "SupportAgent", "agent"),
                Client("Bo", "Staff", "person")
            ),
            ["email"] = new JsonObject
            {
                ["from"] = "Ada",
                ["orderId"] = AgentTake.OrderId.ToString("D", CultureInfo.InvariantCulture),
                ["why"] = AgentTake.Why,
            },
            ["moves"] = moves,
        };
    }

    // The recorded moves in order, each with its number and caption first.
    private static JsonArray Moves(JsonArray recorded)
    {
        if (recorded.Count != Script.Count)
            throw new InvalidOperationException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The recording has {recorded.Count} moves; the script has {Script.Count}."
                )
            );

        var moves = new JsonArray();
        for (var i = 0; i < Script.Count; i++)
        {
            var (by, operation, caption) = Script[i];
            var move = recorded[i].NotNull().DeepClone().AsObject();
            if (
                !string.Equals(move["by"]?.GetValue<string>(), by, StringComparison.Ordinal)
                || !string.Equals(
                    move["operation"]?.GetValue<string>(),
                    operation,
                    StringComparison.Ordinal
                )
            )
                throw new InvalidOperationException(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"Move {i + 1} is not {by}'s {operation}."
                    )
                );
            var copy = new JsonObject { ["move"] = i + 1, ["caption"] = caption };
            foreach (var (name, value) in move.ToList())
            {
                move.Remove(name);
                copy[name] = value;
            }
            moves.Add(copy);
        }
        return moves;
    }

    // The lines of a trigger in the lexicon, from its Trigger: line to its Moved by: line.
    private static JsonObject Rule(string lexicon, string trigger)
    {
        var lines = lexicon.Split('\n');
        var from = Array.FindIndex(
            lines,
            l => l.TrimStart().StartsWith($"Trigger: {trigger} ", StringComparison.Ordinal)
        );
        var to =
            from < 0
                ? -1
                : Array.FindIndex(
                    lines,
                    from,
                    l => l.TrimStart().StartsWith("Moved by:", StringComparison.Ordinal)
                );
        if (from < 0 || to < 0)
            throw new InvalidOperationException(
                $"returns.lexicon has no trigger {trigger} with a Moved by: line."
            );
        return new JsonObject
        {
            ["source"] = "lexicon",
            ["from"] = from + 1,
            ["to"] = to + 1,
        };
    }

    private static JsonObject Lane(string key, string name, string[] states, string? movers) =>
        new()
        {
            ["key"] = key,
            ["name"] = name,
            ["states"] = new JsonArray([.. states.Select(s => (JsonNode)s)]),
            ["movers"] = movers,
        };

    private static JsonObject Client(string name, string role, string kind) =>
        new()
        {
            ["name"] = name,
            ["role"] = role,
            ["kind"] = kind,
        };
}
