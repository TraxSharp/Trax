using Trax.Samples.GraphQLClient.InventoryServer.Trains;

namespace Trax.Samples.GraphQLClient.Gateway.Documents;

/// <summary>The variables of <see cref="GatewayDocuments.GetProduct"/>: the train's input, sent as <c>$input</c>.</summary>
public sealed record ProductVariables(GetProductInput Input);
