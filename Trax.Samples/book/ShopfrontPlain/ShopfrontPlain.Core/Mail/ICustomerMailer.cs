namespace ShopfrontPlain.Mail;

// Emails a customer, by the id their orders carry.
public interface ICustomerMailer
{
    Task Send(string customerId, string message, CancellationToken cancellationToken);
}
