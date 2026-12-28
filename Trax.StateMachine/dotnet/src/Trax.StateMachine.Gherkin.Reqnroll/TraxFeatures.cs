using Trax.Core.Decisions;

namespace Trax.StateMachine.Gherkin.Reqnroll;

/// <summary>
/// Configures the bindings for a test run. Call <see cref="Configure"/> once, from a <c>[BeforeTestRun]</c> hook, after
/// the host under test has started.
/// </summary>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/statemachine-api/feature-bindings">SDK reference</seealso>
public static class TraxFeatures
{
    private static TraxFeatureDriverOptions? s_options;

    /// <summary>Sets what the bindings run against.</summary>
    /// <exception cref="ArgumentException">A required option is not set.</exception>
    public static void Configure(Action<TraxFeatureDriverOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var options = new TraxFeatureDriverOptions();
        configure(options);
        if (!options.HasRequired)
            throw new ArgumentException(
                "TraxFeatures.Configure needs Host, Client, Glossary and Credential set.",
                nameof(configure)
            );
        var unknown = options
            .DecisionAnswers.Keys.Where(d => !options.Glossary.Inner.Decisions.ContainsKey(d))
            .Order(StringComparer.Ordinal)
            .ToList();
        if (unknown.Count > 0)
            throw new ArgumentException(
                "TraxFeatureDriverOptions.Answers names "
                    + string.Join(", ", unknown.Select(d => $"'{d}'"))
                    + ", which the glossary does not declare as a decision.",
                nameof(configure)
            );
        var unarrangeable = options
            .Arrangers.Keys.Where(l =>
                !options.Glossary.Inner.Machines.Values.Any(m => m.Lookups.ContainsKey(l))
            )
            .Order(StringComparer.Ordinal)
            .ToList();
        if (unarrangeable.Count > 0)
            throw new ArgumentException(
                "TraxFeatureDriverOptions.Arrange names "
                    + string.Join(", ", unarrangeable.Select(l => $"'{l}'"))
                    + ", which no machine of the glossary looks up.",
                nameof(configure)
            );
        s_options = options;
    }

    /// <summary>
    /// The decider a host under feature test registers under every key its decisions name, in place of a model
    /// (<c>services.AddKeyedSingleton&lt;IDecider&gt;("default", TraxFeatures.Decider)</c>). A decision is asked when
    /// its state is entered; this one holds the asking until the scenario's When names the outcome, then answers with
    /// the answer that outcome takes, so the features check the routing with no model. An asking no running scenario
    /// owns gets no answer, and its run fails.
    /// </summary>
    public static IDecider Decider => FeatureDecider.Instance;

    internal static TraxFeatureDriverOptions Options =>
        s_options
        ?? throw new InvalidOperationException(
            "The Trax feature bindings are not configured: call TraxFeatures.Configure(...) from a [BeforeTestRun] hook."
        );
}
