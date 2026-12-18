using System.Globalization;
using Shopfront.Mail;
using Shopfront.Trains.RefundReturn.Models;
using Trax.Effect.Services.EffectJunction;

namespace Shopfront.Trains.RefundReturn.Junctions;

// Tells the customer what happened to their return. It runs after the checkpoint, so it takes
// only what the checkpoint keeps: a retry that starts there has nothing else.
internal sealed class EmailCustomerJunction(ICustomerMailer mail)
    : EffectJunction<RefundOutcome, RefundOutcome>
{
    public override async Task<RefundOutcome> Run(RefundOutcome input)
    {
        var message = input.Refunded
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"We have refunded {input.Amount:0.00} for your return."
            )
            : "We have your return. A member of staff will look at it shortly.";
        await mail.Send(input.CustomerId, message, CancellationToken).ConfigureAwait(false);
        return input;
    }
}
