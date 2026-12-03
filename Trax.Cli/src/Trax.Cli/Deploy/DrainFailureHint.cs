namespace Trax.Cli.Deploy;

/// <summary>
/// What a deploy says to do after its drain failed, chosen by the cause the drain's log names: a drain an operator set
/// that is still in force, or anything else (work busy at the timeout, which ends the deploy's drain, or a failure of
/// some other kind).
/// </summary>
internal static class DrainFailureHint
{
    /// <summary>
    /// The words the drain logs when it refused because a drain someone else set is in force (Trax.Effect's
    /// <c>DrainCommand</c>: "A drain {who} set is in force until {when}, ...").
    /// </summary>
    internal const string OperatorsDrain = " set is in force until ";

    /// <summary>
    /// The hint for a drain whose log is <paramref name="log"/>, deploying <paramref name="environment"/>, whose drain
    /// lapses after the timeout and <paramref name="hold"/> when it failed some other way.
    /// </summary>
    public static string For(string log, string environment, TimeSpan hold) =>
        log.Contains(OperatorsDrain, StringComparison.Ordinal)
            ? "A drain someone else set is in force and is left as it is: no host takes new work until it lapses. "
                + "Resume it on the console's scheduler page and deploy again, or run "
                + $"'trax deploy --env {environment} --force' to take it over and roll."
            : "Work still busy at the timeout ends the drain, so the hosts take work again. Let it finish or "
                + $"cancel it, raise drainTimeout, or run 'trax deploy --env {environment} --force' to roll "
                + $"anyway. A drain that failed some other way lapses on its own after the timeout and {hold:c}, or "
                + "Resume on the console's scheduler page ends it.";
}
