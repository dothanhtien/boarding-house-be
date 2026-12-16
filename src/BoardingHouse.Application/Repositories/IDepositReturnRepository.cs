using BoardingHouse.Domain.Payments;

namespace BoardingHouse.Application.Repositories;

public interface IDepositReturnRepository
{
    Task AddAsync(DepositReturn depositReturn, CancellationToken cancellationToken = default);
}
