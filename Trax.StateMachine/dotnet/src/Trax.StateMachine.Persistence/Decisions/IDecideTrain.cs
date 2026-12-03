using Trax.Effect.Services.ServiceTrain;

namespace Trax.StateMachine.Persistence.Decisions;

/// <summary>
/// The library train a state runs when it makes a decision a lexicon declares. Its full name is what a host file's
/// invoke names (<c>Trax.StateMachine.Persistence.Decisions.IDecideTrain</c>), and it is registered by
/// <c>AddStateMachines</c> on every host that serves a machine making one. A host does not implement or call it: the
/// machine queues it when the deciding state is entered, and takes its outcome.
/// </summary>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/statemachine-api/decide-train">SDK reference</seealso>
public interface IDecideTrain : IServiceTrain<DecisionAsking, DecisionChosen>;
