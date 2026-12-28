using BoardingHouse.Application.Services.Email;
using BoardingHouse.Domain.Messaging;

namespace BoardingHouse.Application.Services.Messaging;

// Call it after the business commit, outside any transaction.
// A provider failure is returned, never thrown: check the result
public interface IMessageDispatcher
{
    Task<MessageDeliveryResult> SendEmailAsync(
        OutgoingEmail email,
        MessageKind kind,
        Guid? userId,
        Guid? notificationId = null,
        CancellationToken cancellationToken = default);
}
