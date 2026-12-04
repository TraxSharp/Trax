namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Answers.Answer;

/// <summary>Answers Mutation.answer. Answer an item's question. Feature `questions`.</summary>
public interface IAnswerTrain
    : global::Trax.Effect.Services.ServiceTrain.IServiceTrain<
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.AnswerInput,
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.AnswerResult
    >;
