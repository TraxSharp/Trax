namespace Trax.Samples.GraphQLClient.Gateway.Documents;

/// <summary>The billing server's <c>discover</c> field: one namespace per <c>[TraxQuery(Namespace = ...)]</c>.</summary>
public sealed record BillingDiscover(BillingQueries Billing);
