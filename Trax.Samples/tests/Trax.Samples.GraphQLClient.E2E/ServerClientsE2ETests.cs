using Trax.Core.Extensions;

namespace Trax.Samples.GraphQLClient.E2E;

/// <summary>
/// End-to-end against two real running Trax servers with different schemas, each reached through its own
/// <see cref="TraxClient"/>. Each client queries its own server; a document written for the other server is refused by
/// the server it is sent to, as an answer carrying the GraphQL error rather than a throw. Servers run in-memory, so the
/// suite needs no database.
/// </summary>
[TestFixture]
public class ServerClientsE2ETests
{
    [Test]
    public async Task Inventory_client_reads_a_product_from_the_inventory_server()
    {
        var answer = await SharedServerClientsSetup.Inventory.SendAsync(
            GatewayDocuments.GetProduct,
            new ProductVariables(new GetProductInput("SKU-1"))
        );

        answer.Succeeded.Should().BeTrue(answer.Message);
        var product = answer.Data.NotNull().Discover.Inventory.GetProduct;
        product.Should().Be(new ProductView("SKU-1", "Mechanical Keyboard", 42));
    }

    [Test]
    public async Task Billing_client_reads_an_invoice_from_the_billing_server()
    {
        var answer = await SharedServerClientsSetup.Billing.SendAsync(
            GatewayDocuments.GetInvoice,
            new InvoiceVariables(new GetInvoiceInput("INV-2"))
        );

        answer.Succeeded.Should().BeTrue(answer.Message);
        var invoice = answer.Data.NotNull().Discover.Billing.GetInvoice;
        invoice.Should().Be(new InvoiceView("INV-2", 12_500, "Pending"));
    }

    [Test]
    public async Task The_inventory_server_refuses_a_billing_document()
    {
        var answer = await SharedServerClientsSetup.Inventory.SendAsync(
            GatewayDocuments.GetInvoice,
            new InvoiceVariables(new GetInvoiceInput("INV-1"))
        );

        answer.Succeeded.Should().BeFalse();
        answer.Failure.Should().BeNull("the server answered; it refused the document");
        answer.Errors.Should().NotBeEmpty();
        answer.Data.Should().BeNull();
    }

    [Test]
    public async Task The_billing_server_refuses_an_inventory_document()
    {
        var answer = await SharedServerClientsSetup.Billing.SendAsync(
            GatewayDocuments.GetProduct,
            new ProductVariables(new GetProductInput("SKU-1"))
        );

        answer.Succeeded.Should().BeFalse();
        answer.Failure.Should().BeNull("the server answered; it refused the document");
        answer.Errors.Should().NotBeEmpty();
    }

    [Test]
    public async Task An_unknown_sku_reads_as_the_inventory_servers_fallback()
    {
        var answer = await SharedServerClientsSetup.Inventory.SendAsync(
            GatewayDocuments.GetProduct,
            new ProductVariables(new GetProductInput("SKU-MISSING"))
        );

        answer
            .Data.NotNull()
            .Discover.Inventory.GetProduct.Should()
            .Be(new ProductView("SKU-MISSING", "Unknown", 0));
    }

    [Test]
    public async Task An_unknown_invoice_reads_as_the_billing_servers_fallback()
    {
        var answer = await SharedServerClientsSetup.Billing.SendAsync(
            GatewayDocuments.GetInvoice,
            new InvoiceVariables(new GetInvoiceInput("INV-MISSING"))
        );

        answer
            .Data.NotNull()
            .Discover.Billing.GetInvoice.Should()
            .Be(new InvoiceView("INV-MISSING", 0, "Unknown"));
    }
}
