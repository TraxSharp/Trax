using Trax.Samples.GraphQLClient.BillingServer.Trains;

namespace Trax.Samples.GraphQLClient.Gateway.Documents;

/// <summary>The variables of <see cref="GatewayDocuments.GetInvoice"/>: the train's input, sent as <c>$input</c>.</summary>
public sealed record InvoiceVariables(GetInvoiceInput Input);
