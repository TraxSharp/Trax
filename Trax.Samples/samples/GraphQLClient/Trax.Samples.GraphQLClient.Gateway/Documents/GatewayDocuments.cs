using Trax.Client;

namespace Trax.Samples.GraphQLClient.Gateway.Documents;

/// <summary>
/// The two documents the Gateway sends, one per downstream server, each typed by its variables and its data. They are
/// written out by hand so the sample reads on its own; in an app, <c>trax client --schema &lt;server&gt;.graphql
/// --documents 'ops/*.graphql' --target dotnet</c> generates documents like these from a server's schema file, checking
/// each against it. A document carries no address: the <see cref="TraxClient"/> it is sent through names the server.
/// </summary>
public static class GatewayDocuments
{
    /// <summary>The inventory server's <c>getProduct</c>, under its <c>inventory</c> namespace.</summary>
    public static readonly TraxDocument<ProductVariables, InventoryData> GetProduct = new(
        "GetProduct",
        TraxOperationKind.Query,
        Id: null,
        "query GetProduct($input: GetProductInput!) { discover { inventory { getProduct(input: $input) { sku name quantityOnHand } } } }"
    );

    /// <summary>The billing server's <c>getInvoice</c>, under its <c>billing</c> namespace.</summary>
    public static readonly TraxDocument<InvoiceVariables, BillingData> GetInvoice = new(
        "GetInvoice",
        TraxOperationKind.Query,
        Id: null,
        "query GetInvoice($input: GetInvoiceInput!) { discover { billing { getInvoice(input: $input) { invoiceId amountCents status } } } }"
    );
}
