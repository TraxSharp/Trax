using System.Text.Json.Nodes;

namespace Trax.StateMachine;

/// <summary>
/// Evaluates a declarative <see cref="Rule"/> on a context alone, before any input is known: <see langword="true"/>
/// or <see langword="false"/> when the context decides it, <see langword="null"/> when it turns on what the input will
/// hold (a field read from <see cref="RuleSource.Input"/>) or on a custom rule's handler. <see cref="Rule.All"/> is
/// false once any part is false, <see cref="Rule.Any"/> true once any part is true. Never throws.
/// </summary>
internal static class ContextRuleEvaluator
{
    /// <summary>Whether <paramref name="rule"/> holds of <paramref name="context"/>, or null when the context cannot tell.</summary>
    public static bool? Evaluate(Rule rule, JsonObject context) =>
        rule switch
        {
            Rule.All all => AllOf(all.Rules, context),
            Rule.Any any => AnyOf(any.Rules, context),
            Rule.Custom => null,
            _ when ReadsInput(rule) => null,
            _ => RuleEvaluator.Evaluate(rule, context, input: null),
        };

    private static bool? AllOf(IReadOnlyList<Rule> rules, JsonObject context)
    {
        var unknown = false;
        foreach (var part in rules)
            switch (Evaluate(part, context))
            {
                case false:
                    return false;
                case null:
                    unknown = true;
                    break;
            }
        return unknown ? null : true;
    }

    private static bool? AnyOf(IReadOnlyList<Rule> rules, JsonObject context)
    {
        var unknown = false;
        foreach (var part in rules)
            switch (Evaluate(part, context))
            {
                case true:
                    return true;
                case null:
                    unknown = true;
                    break;
            }
        return unknown ? null : false;
    }

    private static bool ReadsInput(Rule rule) =>
        rule switch
        {
            Rule.Present r => r.Source == RuleSource.Input,
            Rule.Absent r => r.Source == RuleSource.Input,
            Rule.OfType r => r.Source == RuleSource.Input,
            Rule.NonEmpty r => r.Source == RuleSource.Input,
            Rule.OneOf r => r.Source == RuleSource.Input,
            Rule.Compare r => r.Source == RuleSource.Input,
            Rule.Count r => r.Source == RuleSource.Input,
            Rule.Length r => r.Source == RuleSource.Input,
            Rule.BoolEquals r => r.Source == RuleSource.Input,
            Rule.ArrayOf r => r.Source == RuleSource.Input,
            _ => true,
        };
}
