using System.Linq.Expressions;
using System.Text.Json.Nodes;

namespace Trax.StateMachine;

/// <summary>
/// A field to build a guard/validator rule over. Terminal methods return the <see cref="Rule"/>. A comparison's bound
/// must be finite: <see cref="double.NaN"/> or an infinity throws <see cref="ArgumentOutOfRangeException"/>.
/// </summary>
public sealed class FieldMatcher(RuleSource source, string field)
{
    private readonly bool _absentOr;

    private FieldMatcher(RuleSource source, string field, bool absentOr)
        : this(source, field) => _absentOr = absentOr;

    /// <summary>
    /// The rule that follows also holds when the field is missing or null:
    /// <c>Input((GiftInput i) =&gt; i.Message).AbsentOr().LengthAtMost(200)</c> is
    /// <c>Any(Absent, Length)</c>, the IR the long form writes.
    /// </summary>
    public FieldMatcher AbsentOr() => new(source, field, absentOr: true);

    // The rule as written, or, after AbsentOr(), that rule or the field's absence.
    private Rule Or(Rule rule) =>
        _absentOr ? new Rule.Any([new Rule.Absent(source, field), rule]) : rule;

    /// <summary>The field is present and not null.</summary>
    public Rule Present() => Or(new Rule.Present(source, field));

    /// <summary>The field is missing or null.</summary>
    public Rule Absent() => Or(new Rule.Absent(source, field));

    /// <summary>A non-empty string or array.</summary>
    public Rule NonEmpty() => Or(new Rule.NonEmpty(source, field));

    /// <summary>A string field whose value is one of a fixed set.</summary>
    public Rule IsOneOf(params string[] values) => Or(new Rule.OneOf(source, field, values));

    /// <summary>The field is present and of the given JSON type.</summary>
    public Rule OfType(JsonFieldType type) => Or(new Rule.OfType(source, field, type));

    /// <summary>A numeric field greater than a constant.</summary>
    public Rule GreaterThan(double value) =>
        Or(
            new Rule.Compare(
                source,
                field,
                CompareOp.GreaterThan,
                Finite(value, nameof(GreaterThan))
            )
        );

    /// <summary>A numeric field less than a constant (<c>lt</c> in the IR).</summary>
    public Rule LessThan(double value) =>
        Or(new Rule.Compare(source, field, CompareOp.LessThan, Finite(value, nameof(LessThan))));

    /// <summary>A numeric field greater than or equal to a constant (<c>gte</c> in the IR).</summary>
    public Rule AtLeast(double value) =>
        Or(
            new Rule.Compare(
                source,
                field,
                CompareOp.GreaterOrEqual,
                Finite(value, nameof(AtLeast))
            )
        );

    /// <summary>A numeric field less than or equal to a constant (<c>lte</c> in the IR).</summary>
    public Rule AtMost(double value) =>
        Or(new Rule.Compare(source, field, CompareOp.LessOrEqual, Finite(value, nameof(AtMost))));

    /// <summary>A numeric field equal to a constant.</summary>
    public Rule EqualTo(double value) =>
        Or(new Rule.Compare(source, field, CompareOp.EqualTo, Finite(value, nameof(EqualTo))));

    // A NaN bound makes every comparison false, and an infinite one cannot be written to the IR, whose JSON has no
    // number for it; both are refused here, where the rule is written, rather than later.
    private double Finite(double value, string method) =>
        double.IsFinite(value)
            ? value
            : throw new ArgumentOutOfRangeException(
                nameof(value),
                value,
                $"{method}({value.ToString(System.Globalization.CultureInfo.InvariantCulture)}) on '{field}' "
                    + "needs a finite bound. NaN makes every comparison false, and the IR has no number for an infinity."
            );

    /// <summary>An array field with more than <paramref name="value"/> elements.</summary>
    public Rule CountGreaterThan(int value) =>
        Or(new Rule.Count(source, field, CompareOp.GreaterThan, value));

    /// <summary>An array field with at least <paramref name="value"/> elements.</summary>
    public Rule CountAtLeast(int value) =>
        Or(new Rule.Count(source, field, CompareOp.GreaterOrEqual, value));

    /// <summary>A string field whose length is greater than a constant.</summary>
    public Rule LengthGreaterThan(int value) =>
        Or(new Rule.Length(source, field, CompareOp.GreaterThan, value));

    /// <summary>A string field whose length is at most a constant (<c>lte</c> in the IR).</summary>
    public Rule LengthAtMost(int value) =>
        Or(new Rule.Length(source, field, CompareOp.LessOrEqual, value));

    /// <summary>A string field whose length is at least a constant.</summary>
    public Rule LengthAtLeast(int value) =>
        Or(new Rule.Length(source, field, CompareOp.GreaterOrEqual, value));

    /// <summary>A boolean field equal to <see langword="true"/>.</summary>
    public Rule IsTrue() => Or(new Rule.BoolEquals(source, field, Value: true));

    /// <summary>A boolean field equal to <see langword="false"/>.</summary>
    public Rule IsFalse() => Or(new Rule.BoolEquals(source, field, Value: false));

    /// <summary>An array field whose every element is of the given JSON type.</summary>
    public Rule ArrayOf(JsonFieldType type) => Or(new Rule.ArrayOf(source, field, type));

    /// <summary>
    /// A date-time field (with a zone) at most <paramref name="duration"/> before the time of the move:
    /// <c>Field((ReturnContext c) =&gt; c.DeliveredAt).Within(TimeSpan.FromDays(30))</c>.
    /// </summary>
    public Rule Within(TimeSpan duration) =>
        Or(new Rule.Age(source, field, CompareOp.LessOrEqual, duration));

    /// <summary>A date-time field (with a zone) more than <paramref name="duration"/> before the time of the move.</summary>
    public Rule OlderThan(TimeSpan duration) =>
        Or(new Rule.Age(source, field, CompareOp.GreaterThan, duration));
}
