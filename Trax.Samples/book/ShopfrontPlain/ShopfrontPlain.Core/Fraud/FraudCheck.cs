namespace ShopfrontPlain.Fraud;

// Asks the live decider whether to hold the order, and the candidate beside it. A candidate that
// fails, disagrees or is slow changes nothing about the order; it is waited for a second at most.
public sealed class FraudCheck(
    IFraudDecider live,
    ICandidateFraudDecider candidate,
    TimeProvider clock,
    ILogger<FraudCheck> logger
)
{
    private static readonly TimeSpan ShadowWait = TimeSpan.FromSeconds(1);

    public async Task<FraudDecision> Decide(OrderRisk risk, CancellationToken ct)
    {
        var shadow = AskCandidate(risk, ct);
        var yes = await live.LooksFraudulent(risk, ct).ConfigureAwait(false);
        var hold = yes >= 0.5;

        double? shadowYes;
        try
        {
            shadowYes = await shadow.WaitAsync(ShadowWait, clock, ct).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            shadowYes = null;
        }
        return new FraudDecision(
            yes,
            hold,
            shadowYes,
            shadowYes is { } s ? s >= 0.5 == hold : null
        );
    }

    private async Task<double?> AskCandidate(OrderRisk risk, CancellationToken ct)
    {
        try
        {
            return await candidate.LooksFraudulent(risk, ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "The candidate fraud decider failed.");
            return null;
        }
    }
}
