using BoardingHouse.Application.Services.Email;
using BoardingHouse.Domain.Messaging;

namespace BoardingHouse.Application.Services.Messaging;

/// <summary>
/// The only way to send a message: applies the channel's mode and redirect, then logs the attempt in
/// <c>message_deliveries</c>. Call it after the business commit, outside any transaction; it never throws for a
/// provider failure.
/// </summary>
public interface IMessageDispatcher
{
    Task<MessageDeliveryResult> SendEmailAsync(
        OutgoingEmail email, MessageKind kind, Guid? userId, CancellationToken cancellationToken = default);
}
