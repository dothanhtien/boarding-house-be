using BoardingHouse.Domain.Payments;

namespace BoardingHouse.Application.Repositories;

public interface IPaymentRepository
{
    Task AddAsync(Payment payment, CancellationToken cancellationToken = default);

    Task<Guid?> GetInvoiceIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task<PaymentStatus?> GetStatusAsync(Guid id, CancellationToken cancellationToken = default);

    Task<Payment?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken = default);

    Task<List<Payment>> ListPendingForUpdateByInvoiceIdAsync(Guid invoiceId, CancellationToken cancellationToken = default);

    Task<Payment?> FindPendingGatewayPaymentAsync(
        Guid invoiceId, DateTimeOffset createdAfter, CancellationToken cancellationToken = default);

    Task<bool> ExistsPendingManualPaymentAsync(Guid invoiceId, CancellationToken cancellationToken = default);

    Task<decimal> SumConfirmedPaidByAsync(
        Guid invoiceId, DateOnly lastDay, Guid excludingPaymentId, CancellationToken cancellationToken = default);

    Task<List<Guid>> ListStaleGatewayPaymentIdsAsync(DateTimeOffset createdBefore, CancellationToken cancellationToken = default);
}
