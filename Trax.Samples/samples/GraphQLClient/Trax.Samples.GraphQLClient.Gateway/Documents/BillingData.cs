namespace Trax.Samples.GraphQLClient.Gateway.Documents;

/// <summary>The data of <see cref="GatewayDocuments.GetInvoice"/>: <c>discover { billing { getInvoice } }</c>.</summary>
public sealed record BillingData(BillingDiscover Discover);
