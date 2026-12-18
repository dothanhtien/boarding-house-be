namespace BoardingHouse.Application.Services.Email;

/// <summary>
/// Hands one mail to the provider. Throws when the provider refuses it. Call it only through
/// <see cref="Messaging.IMessageDispatcher"/>, which applies <c>Email:Mode</c> and logs every mail.
/// </summary>
public interface IEmailSender
{
    /// <returns>The provider's message id (the SMTP <c>Message-ID</c>), if it has one.</returns>
    Task<string?> SendAsync(OutgoingEmail email, CancellationToken cancellationToken = default);
}
