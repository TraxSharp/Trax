namespace Trax.Samples.GraphQLClient.Gateway.Documents;

/// <summary>The fields <see cref="GatewayDocuments.GetInvoice"/> selects from the billing server's <c>GetInvoiceOutput</c>.</summary>
public sealed record InvoiceView(string InvoiceId, int AmountCents, string Status);
