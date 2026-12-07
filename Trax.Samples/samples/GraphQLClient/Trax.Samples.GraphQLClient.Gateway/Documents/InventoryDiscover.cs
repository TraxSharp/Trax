namespace Trax.Samples.GraphQLClient.Gateway.Documents;

/// <summary>The inventory server's <c>discover</c> field: one namespace per <c>[TraxQuery(Namespace = ...)]</c>.</summary>
public sealed record InventoryDiscover(InventoryQueries Inventory);
