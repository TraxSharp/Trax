using Trax.Core.Decisions;
using Trax.Core.Exceptions;
using Trax.Effect.Services.EffectJunction;

namespace Trax.StateMachine.Persistence.Decisions;

/// <summary>
/// The last step of <see cref="DecideTrain"/>: the decision Core made, as the deciding state's outcomes read it. An
/// answer below its bar is no answer (unsure), unless the decision refuses to guess, when it fails the run.
/// </summary>
internal sealed class TakeAnswerJunction(DecisionCatalog catalog)
    : EffectJunction<DataDecision, DecisionChosen>
{
    public override Task<DecisionChosen> Run(DataDecision input)
    {
        if (catalog.Named(input.Key) is not { } decision)
            throw new TrainException(
                $"The decision '{input.Key}' is not one the machines this host serves declare."
            );
        if (!input.Unsure)
            return Task.FromResult(new DecisionChosen(input.Choice, input.Confidence));
        if (decision.RefusesToGuess)
            throw new TrainException(
                $"The decision '{decision.Name}' refuses to guess, and the decider was not sure enough of "
                    + $"{input.Choice} to take it."
            );
        return Task.FromResult(new DecisionChosen(Choice: null, input.Confidence));
    }
}
