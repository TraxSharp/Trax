using System.ComponentModel.DataAnnotations;

namespace ShopfrontPlain.Parcels;

// A checkout's parcel. The fake courier moves it by timers alone: a minute packed, a minute in
// transit, then delivered. A real one would send scans.
public sealed class Parcel
{
    public static readonly TimeSpan StepTime = TimeSpan.FromMinutes(1);

    public Guid Id { get; set; }
    public Guid CheckoutId { get; set; }
    public ParcelState State { get; set; }

    // When it moves on; null once delivered.
    public DateTime? DueAt { get; set; }

    [ConcurrencyCheck]
    public int Revision { get; set; }
}
