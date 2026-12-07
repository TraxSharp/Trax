using Trax.Core.Junction;

namespace Trax.Samples.ContractSchema.Widgets.Tracker.Items.Junctions;

/// <summary>Looks the item up in the catalog.</summary>
public sealed class FindItemJunction(WidgetCatalog catalog) : Junction<ItemQuery, ItemAnswer?>
{
    public override Task<ItemAnswer?> Run(ItemQuery input) =>
        Task.FromResult(catalog.Find(input.Owner, input.Repo, input.Number));
}
