using Trax.Samples.ContractSchema.E2E.Ollo.Trains.Answers.Answer.Junctions;

namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Answers.Answer;

/// <summary>Answers Mutation.answer. Answer an item's question. Feature `questions`.</summary>
// [TraxAuthorize] admits any signed-in caller. Decide who may call this field: narrow it with Roles
// or Policy. The field is idempotent: its answers are kept per caller, so it stays signed-in only.
[global::Trax.Effect.Attributes.TraxAuthorize]
public class AnswerTrain
    : global::Trax.Effect.Services.ServiceTrain.ServiceTrain<
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.AnswerInput,
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.AnswerResult
    >,
        IAnswerTrain
{
    protected override global::System.Threading.Tasks.Task<global::Trax.Core.Functional.Either<
        global::System.Exception,
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.AnswerResult
    >> Junctions() => Chain<AnswerJunction>().Resolve();
}
