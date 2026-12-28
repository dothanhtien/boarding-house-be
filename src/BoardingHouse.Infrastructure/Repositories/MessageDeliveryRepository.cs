using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Messaging;
using BoardingHouse.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BoardingHouse.Infrastructure.Repositories;

public class MessageDeliveryRepository(AppDbContext context) : IMessageDeliveryRepository
{
    public async Task AddAsync(MessageDelivery delivery, CancellationToken cancellationToken = default) =>
        await context.MessageDeliveries.AddAsync(delivery, cancellationToken);

    public Task<DateTimeOffset?> GetSentAtAsync(Guid notificationId, CancellationToken cancellationToken = default) =>
        context.MessageDeliveries
            .Where(d => d.NotificationId == notificationId && d.Status != MessageDeliveryStatus.Failed)
            .MinAsync(d => (DateTimeOffset?)d.AttemptedAt, cancellationToken);
}
