using System.Text.Json.Nodes;
using Trax.Core.Extensions;

namespace Trax.StateMachine.Features;

/// <summary>
/// What makes an outcome safe to take a <c>costly</c> answer on, read off its rule as the IR writes it: one rule that
/// cannot hold on the judged field alone, and a later one that holds where it fails. A lexicon's <c>Decides:</c> and a
/// C# machine's <c>Decides</c> are held to these same checks.
/// </summary>
internal static class CostlyAnswers
{
    /// <summary>Whether <paramref name="rule"/> is a rule of kind <paramref name="kind"/>.</summary>
    internal static bool IsKind(JsonObject rule, string kind) =>
        string.Equals(rule["rule"]?.GetValue<string>(), kind, StringComparison.Ordinal);

    /// <summary>
    /// Whether the rule cannot hold on the judged field alone: some part of every way it can hold reads another context
    /// field or a custom rule.
    /// </summary>
    internal static bool Guarded(JsonObject rule, string about)
    {
        if (IsKind(rule, "custom"))
            return true;
        if (IsKind(rule, "all"))
            return rule["rules"]
                .NotNull()
                .AsArray()
                .Any(r => Guarded(r.NotNull().AsObject(), about));
        if (IsKind(rule, "any"))
            return rule["rules"]
                .NotNull()
                .AsArray()
                .All(r => Guarded(r.NotNull().AsObject(), about));
        return string.Equals(
                rule["source"]?.GetValue<string>(),
                "context",
                StringComparison.Ordinal
            ) && !string.Equals(rule["field"]?.GetValue<string>(), about, StringComparison.Ordinal);
    }

    /// <summary>Whether <paramref name="b"/> holds exactly where <paramref name="a"/> fails, for one comparison each on the same field.</summary>
    internal static bool Complements(JsonObject a, JsonObject b)
    {
        string? Str(JsonObject r, string key) => r[key] is JsonValue v ? v.ToJsonString() : null;
        if (
            !string.Equals(Str(a, "source"), Str(b, "source"), StringComparison.Ordinal)
            || !string.Equals(Str(a, "field"), Str(b, "field"), StringComparison.Ordinal)
            || a["source"] is null
        )
            return false;
        var kindA = a["rule"].NotNull().GetValue<string>();
        var kindB = b["rule"].NotNull().GetValue<string>();
        if (kindA is "present" or "absent")
            return (kindA, kindB) is ("present", "absent") or ("absent", "present");
        if (!string.Equals(kindA, kindB, StringComparison.Ordinal))
            return false;
        if (kindA is "boolEquals")
            return a["value"].NotNull().GetValue<bool>() != b["value"].NotNull().GetValue<bool>();
        if (kindA is not ("compare" or "count" or "length"))
            return false;
        if (a["value"].NotNull().GetValue<double>() != b["value"].NotNull().GetValue<double>())
            return false;
        return (a["op"].NotNull().GetValue<string>(), b["op"].NotNull().GetValue<string>())
            is
                ("gt", "lte")
                or
                ("lte", "gt")
                or
                ("gte", "lt")
                or
                ("lt", "gte");
    }
}
