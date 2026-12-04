namespace Trax.Samples.GraphQLClient.Gateway.Documents;

/// <summary>The data of <see cref="GatewayDocuments.GetProduct"/>: <c>discover { inventory { getProduct } }</c>.</summary>
public sealed record InventoryData(InventoryDiscover Discover);
