using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Messaging;
using BoardingHouse.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BoardingHouse.Infrastructure.Repositories;

public class MessageDeliveryRepository(AppDbContext context) : IMessageDeliveryRepository
{
    public async Task AddAsync(MessageDelivery delivery, CancellationToken cancellationToken = default) =>
        await context.MessageDeliveries.AddAsync(delivery, cancellationToken);

    public Task<int> CountSentAsync(
        MessageChannel channel, DateTimeOffset since, CancellationToken cancellationToken = default) =>
        context.MessageDeliveries.CountAsync(
            d => d.Channel == channel && d.Status == MessageDeliveryStatus.Sent && d.AttemptedAt >= since,
            cancellationToken);
}
