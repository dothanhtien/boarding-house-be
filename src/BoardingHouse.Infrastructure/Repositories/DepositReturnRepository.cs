using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Payments;
using BoardingHouse.Infrastructure.Persistence;

namespace BoardingHouse.Infrastructure.Repositories;

public class DepositReturnRepository(AppDbContext context) : IDepositReturnRepository
{
    public async Task AddAsync(DepositReturn depositReturn, CancellationToken cancellationToken = default) =>
        await context.DepositReturns.AddAsync(depositReturn, cancellationToken);
}
