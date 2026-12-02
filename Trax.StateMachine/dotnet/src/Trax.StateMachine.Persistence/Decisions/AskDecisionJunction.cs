using Trax.Core.Exceptions;
using Trax.Effect.Services.EffectJunction;

namespace Trax.StateMachine.Persistence.Decisions;

/// <summary>
/// The first step of <see cref="DecideTrain"/>: finds the decision the asking names in the host file, checks that the
/// machine and state it says it comes from make that decision, and hands on only the judged value, with the question
/// it is asked as. Anything wrong here fails the run the same way every time, so it is never retried.
/// </summary>
internal sealed class AskDecisionJunction(DecisionCatalog catalog)
    : EffectJunction<DecisionAsking, DecisionAbout>
{
    public override Task<DecisionAbout> Run(DecisionAsking input)
    {
        if (
            catalog.At(input.Machine, input.State) is not { } decision
            || !string.Equals(decision.Name, input.Decision, StringComparison.Ordinal)
        )
            throw new TrainException(
                $"The machine '{input.Machine}' does not decide '{input.Decision}' in {input.State} in the "
                    + "machines this host serves, so there is no question to ask."
            );
        if (input.About is not { } about)
            throw new TrainException(
                $"The decision '{decision.Name}' judges {decision.About}, which holds nothing on this instance, so "
                    + "there is nothing to ask about."
            );
        return Task.FromResult(new DecisionAbout(about) { Question = catalog.Question(decision) });
    }
}
