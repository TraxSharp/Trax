namespace Trax.Samples.ContractSchema.Widgets.Tracker.Items;

/// <summary>Tracker's <c>Item</c> type.</summary>
public sealed record ItemAnswer(ItemKind Kind, string Title, IReadOnlyList<ItemNote> Notes);
