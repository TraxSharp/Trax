using Microsoft.EntityFrameworkCore;
using ShopfrontPlain.Data;

namespace ShopfrontPlain.Catalogue;

public static class CatalogueEndpoints
{
    // What the shop sells, to anyone who asks.
    public static RouteHandlerBuilder MapCatalogue(this IEndpointRouteBuilder app) =>
        app.MapGet(
                "/api/products",
                async (ShopDbContext db, CancellationToken ct) =>
                    Results.Ok(
                        await db
                            .Products.AsNoTracking()
                            .OrderBy(p => p.Sku)
                            .Select(p => new ProductRow(p.Sku, p.Name, p.Price, p.Stock))
                            .ToListAsync(ct)
                            .ConfigureAwait(false)
                    )
            )
            .AllowAnonymous();
}
