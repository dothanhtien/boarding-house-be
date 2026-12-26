namespace BoardingHouse.Application.Services.Email;

// Call it only through IMessageDispatcher: it applies Email:Mode and the redirect, without which test data mails real
// people. Throws EmailProviderUnavailableException when no mail can go out for now
public interface IEmailSender
{
    /// <returns>The provider's message id (the SMTP <c>Message-ID</c>), if it has one.</returns>
    Task<string?> SendAsync(OutgoingEmail email, CancellationToken cancellationToken = default);
}
