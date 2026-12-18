namespace ShopfrontPlain.Mail;

// Writes each email to the log. A real shop sends it.
public sealed class FakeCustomerMailer(ILogger<FakeCustomerMailer> logger) : ICustomerMailer
{
    // Set it, and the next email fails the way an unreachable mail server does.
    public bool NextSendFails { get; set; }

    public Task Send(string customerId, string message, CancellationToken cancellationToken)
    {
        if (NextSendFails)
        {
            NextSendFails = false;
            throw new HttpRequestException("The mail server did not answer.");
        }

        logger.LogInformation("Email to {CustomerId}: {Message}", customerId, message);
        return Task.CompletedTask;
    }
}
