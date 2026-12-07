namespace Trax.Samples.GraphQLClient.Gateway.Documents;

/// <summary>The fields <see cref="GatewayDocuments.GetProduct"/> selects from the inventory server's <c>GetProductOutput</c>.</summary>
public sealed record ProductView(string Sku, string Name, int QuantityOnHand);
