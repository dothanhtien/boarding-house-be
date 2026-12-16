using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.DepositReturns;

namespace BoardingHouse.Application.Services;

public interface IDepositReturnService
{
    Task<PagedResult<DepositReturnResponse>> GetAllAsync(
        DepositReturnListQuery query, CancellationToken cancellationToken = default);
    Task<DepositReturnDetailResponse> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<DepositReturnDetailResponse> CreateAsync(
        Guid leaseId, CreateDepositReturnRequest request, CancellationToken cancellationToken = default);
    Task<DepositReturnDetailResponse> UpdateAsync(
        Guid id, UpdateDepositReturnRequest request, CancellationToken cancellationToken = default);
    Task<DepositReturnDetailResponse> CompleteAsync(
        Guid id, CompleteDepositReturnRequest request, CancellationToken cancellationToken = default);
    Task<DepositReturnDetailResponse> CancelAsync(Guid id, CancellationToken cancellationToken = default);
}
