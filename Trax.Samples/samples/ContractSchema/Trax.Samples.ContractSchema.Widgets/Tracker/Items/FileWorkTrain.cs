using Trax.Core.Functional;
using Trax.Effect.Attributes;
using Trax.Effect.Services.ServiceTrain;
using Trax.Samples.ContractSchema.Widgets.Tracker.Items.Junctions;

namespace Trax.Samples.ContractSchema.Widgets.Tracker.Items;

/// <summary>
/// Answers <c>Mutation.fileWork</c>: files an item. The contract makes it idempotent on
/// <c>input.idempotencyKey</c>, so a retried call files nothing more.
/// </summary>
[TraxAuthorize]
public sealed class FileWorkTrain : ServiceTrain<FileWorkInput, FileWorkResult>, IFileWorkTrain
{
    protected override Task<Either<Exception, FileWorkResult>> Junctions() =>
        Chain<FileWorkJunction>().Resolve();
}
