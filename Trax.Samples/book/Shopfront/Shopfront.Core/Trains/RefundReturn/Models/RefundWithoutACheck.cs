using Trax.Core.Decisions;

namespace Shopfront.Trains.RefundReturn.Models;

[Asks(
    "Can this refund be paid without a person checking it first?",
    Yes = "Pay it now: the amount is small and the reason is clear.",
    No = "A person checks it first."
)]
public sealed class RefundWithoutACheck;
