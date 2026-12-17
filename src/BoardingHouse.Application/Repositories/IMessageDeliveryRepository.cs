using BoardingHouse.Domain.Messaging;

namespace BoardingHouse.Application.Repositories;

public interface IMessageDeliveryRepository
{
    Task AddAsync(MessageDelivery delivery, CancellationToken cancellationToken = default);
    Task<int> CountSentAsync(MessageChannel channel, DateTimeOffset since, CancellationToken cancellationToken = default);
}
