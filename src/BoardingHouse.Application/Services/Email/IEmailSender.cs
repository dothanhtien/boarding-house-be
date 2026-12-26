namespace BoardingHouse.Application.Services.Email;

// Call it only through IMessageDispatcher: it applies Email:Mode and the redirect, without which test data mails real
// people. Throws EmailQuotaExceededException when the provider refuses every mail for now
public interface IEmailSender
{
    /// <returns>The provider's message id (the SMTP <c>Message-ID</c>), if it has one.</returns>
    Task<string?> SendAsync(OutgoingEmail email, CancellationToken cancellationToken = default);
}
