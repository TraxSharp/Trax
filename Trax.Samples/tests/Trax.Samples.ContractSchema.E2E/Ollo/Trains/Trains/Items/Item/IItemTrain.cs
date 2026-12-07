namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Items.Item;

/// <summary>Answers Query.item. An item, or null when the server doesn't know it or the caller may not see it.</summary>
public interface IItemTrain
    : global::Trax.Effect.Services.ServiceTrain.IServiceTrain<
        ItemInput,
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.Item?
    >;
