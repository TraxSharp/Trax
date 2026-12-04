namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Files.File;

/// <summary>Answers Mutation.file. File a meeting's action or decision. Feature `filing`.</summary>
public interface IFileTrain
    : global::Trax.Effect.Services.ServiceTrain.IServiceTrain<
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.FileInput,
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.FileResult
    >;
