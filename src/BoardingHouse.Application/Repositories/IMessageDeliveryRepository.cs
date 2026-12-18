using BoardingHouse.Domain.Messaging;

namespace BoardingHouse.Application.Repositories;

public interface IMessageDeliveryRepository
{
    Task AddAsync(MessageDelivery delivery, CancellationToken cancellationToken = default);
}
