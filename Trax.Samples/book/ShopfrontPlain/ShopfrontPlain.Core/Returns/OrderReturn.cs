using System.ComponentModel.DataAnnotations;

namespace ShopfrontPlain.Returns;

public sealed class OrderReturn
{
    public Guid Id { get; set; }
    public required string CustomerId { get; set; }
    public ReturnState State { get; set; }
    public string? OrderId { get; set; }
    public string? Reason { get; set; }

    // Bumped on every move and checked on save, so two racing moves cannot both land.
    [ConcurrencyCheck]
    public int Revision { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
