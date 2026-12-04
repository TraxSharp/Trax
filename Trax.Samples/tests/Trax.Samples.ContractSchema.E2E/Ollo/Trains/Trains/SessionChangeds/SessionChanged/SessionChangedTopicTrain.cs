using Trax.Samples.ContractSchema.E2E.Ollo.Trains.SessionChangeds.SessionChanged.Junctions;

namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.SessionChangeds.SessionChanged;

/// <summary>Admits a subscriber to Subscription.sessionChanged and answers the topic it hears, which the host sends events on with ITopicEventSender. It runs again on the socket's re-check, and a subscriber it no longer admits, or refuses, is ended.</summary>
// [TraxAuthorize] admits any signed-in caller. Decide who may call this field: narrow it with Roles
// or Policy, or mark the train [TraxAllowAnonymous] instead if anyone may, as the schema may say.
[global::Trax.Effect.Attributes.TraxAuthorize]
public class SessionChangedTopicTrain
    : global::Trax.Effect.Services.ServiceTrain.ServiceTrain<SessionChangedInput, string>,
        ISessionChangedTopicTrain
{
    protected override global::System.Threading.Tasks.Task<global::Trax.Core.Functional.Either<
        global::System.Exception,
        string
    >> Junctions() => Chain<SessionChangedTopicJunction>().Resolve();
}
