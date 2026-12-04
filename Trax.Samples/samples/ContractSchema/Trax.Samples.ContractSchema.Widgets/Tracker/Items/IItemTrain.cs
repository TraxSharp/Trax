using Trax.Effect.Services.ServiceTrain;

namespace Trax.Samples.ContractSchema.Widgets.Tracker.Items;

public interface IItemTrain : IServiceTrain<ItemQuery, ItemAnswer?>;
