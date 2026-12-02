using Trax.Core.Extensions;
using Trax.Core.Functional;
using Trax.Effect.Services.ServiceTrain;

namespace Trax.StateMachine.Persistence.Decisions;

/// <summary>
/// The one train every decision a lexicon declares runs as. It reads the decision from the host file by the name its
/// input carries, asks the decider registered under the decision's key about the judged value alone, and answers the
/// choice and its confidence for the deciding state's outcomes. The decision is recorded as any train's is.
/// </summary>
/// <remarks>
/// A decider that throws (an outage, a throttle) fails the run with its own exception, which the outcome delivery
/// requeues a bounded number of times (<see cref="DecisionRetries"/>). An answer that does not fit, a decision that
/// cannot be found and a guess a decision refuses fail it with a <see cref="Trax.Core.Exceptions.TrainException"/>,
/// which is never retried: the state takes its failed outcome.
/// </remarks>
internal sealed class DecideTrain : ServiceTrain<DecisionAsking, DecisionChosen>, IDecideTrain
{
    protected override Task<Either<Exception, DecisionChosen>> Junctions() =>
        Chain<AskDecisionJunction>()
            .Decide<DecisionAbout>(q => q.Ask(about => about.Question.NotNull()))
            .Chain<TakeAnswerJunction>()
            .Resolve();
}
