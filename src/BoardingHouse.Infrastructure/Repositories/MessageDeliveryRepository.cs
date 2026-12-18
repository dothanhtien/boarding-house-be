using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Messaging;
using BoardingHouse.Infrastructure.Persistence;

namespace BoardingHouse.Infrastructure.Repositories;

public class MessageDeliveryRepository(AppDbContext context) : IMessageDeliveryRepository
{
    public async Task AddAsync(MessageDelivery delivery, CancellationToken cancellationToken = default) =>
        await context.MessageDeliveries.AddAsync(delivery, cancellationToken);
}
