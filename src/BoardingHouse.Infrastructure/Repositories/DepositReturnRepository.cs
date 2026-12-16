using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Payments;
using BoardingHouse.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BoardingHouse.Infrastructure.Repositories;

public class DepositReturnRepository(AppDbContext context) : IDepositReturnRepository
{
    public async Task AddAsync(DepositReturn depositReturn, CancellationToken cancellationToken = default) =>
        await context.DepositReturns.AddAsync(depositReturn, cancellationToken);

    public Task<DepositReturn?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken = default) =>
        context.DepositReturns
            .FromSql($"SELECT * FROM deposit_returns WHERE id = {id} FOR UPDATE")
            .FirstOrDefaultAsync(cancellationToken);
}
