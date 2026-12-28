using System.ComponentModel.DataAnnotations;

namespace ShopfrontPlain.Catalogue;

public sealed class Product
{
    [Key]
    public required string Sku { get; set; }
    public required string Name { get; set; }
    public decimal Price { get; set; }
    public int Stock { get; set; }

    // Postgres's row version. A save that finds the row changed since it was read is refused.
    [Timestamp]
    public uint Version { get; set; }
}
