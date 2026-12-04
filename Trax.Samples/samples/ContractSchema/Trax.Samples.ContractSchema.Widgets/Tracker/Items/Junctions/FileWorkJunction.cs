using Trax.Core.Junction;

namespace Trax.Samples.ContractSchema.Widgets.Tracker.Items.Junctions;

/// <summary>Files the item in the catalog.</summary>
public sealed class FileWorkJunction(WidgetCatalog catalog)
    : Junction<FileWorkInput, FileWorkResult>
{
    public override Task<FileWorkResult> Run(FileWorkInput input) =>
        Task.FromResult(new FileWorkResult(catalog.File(input.Title, input.Kind), input.Title));
}
