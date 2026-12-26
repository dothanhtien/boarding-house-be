using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Payments;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Infrastructure.Persistence.Converters;

namespace BoardingHouse.Infrastructure.Repositories;

public class PaymentRepository(AppDbContext context) : IPaymentRepository
{
    private static readonly string PendingStatus =
        (string)PaymentStatusDbValueConverter.Instance.ConvertToProvider(PaymentStatus.Pending)!;

    public async Task AddAsync(Payment payment, CancellationToken cancellationToken = default) =>
        await context.Payments.AddAsync(payment, cancellationToken);

    public Task<Guid?> GetInvoiceIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        context.Payments
            .Where(p => p.Id == id)
            .Select(p => p.InvoiceId)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<PaymentStatus?> GetStatusAsync(Guid id, CancellationToken cancellationToken = default) =>
        context.Payments
            .Where(p => p.Id == id)
            .Select(p => (PaymentStatus?)p.Status)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<Payment?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken = default) =>
        context.Payments
            .FromSql($"SELECT * FROM payments WHERE id = {id} FOR UPDATE")
            .FirstOrDefaultAsync(cancellationToken);

    public Task<List<Payment>> ListPendingForUpdateByInvoiceIdAsync(
        Guid invoiceId, CancellationToken cancellationToken = default) =>
        context.Payments
            .FromSql($"SELECT * FROM payments WHERE invoice_id = {invoiceId} AND status = {PendingStatus} ORDER BY id FOR UPDATE")
            .ToListAsync(cancellationToken);

    public Task<Payment?> FindPendingGatewayPaymentAsync(
        Guid invoiceId, DateTimeOffset createdAfter, CancellationToken cancellationToken = default) =>
        context.Payments
            .Where(p => p.InvoiceId == invoiceId
                && p.Status == PaymentStatus.Pending
                && p.Method != PaymentMethod.Cash
                && p.Method != PaymentMethod.BankTransfer
                && p.CreatedAt > createdAfter)
            .OrderByDescending(p => p.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<bool> ExistsPendingManualPaymentAsync(Guid invoiceId, CancellationToken cancellationToken = default) =>
        context.Payments.AnyAsync(
            p => p.InvoiceId == invoiceId
                && p.Status == PaymentStatus.Pending
                && (p.Method == PaymentMethod.Cash || p.Method == PaymentMethod.BankTransfer),
            cancellationToken);

    public Task<decimal> SumConfirmedPaidByAsync(
        Guid invoiceId, DateOnly lastDay, Guid excludingPaymentId, CancellationToken cancellationToken = default)
    {
        var dayAfter = new DateTimeOffset(lastDay.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

        return context.Payments
            .Where(p => p.InvoiceId == invoiceId
                && p.Id != excludingPaymentId
                && p.Status == PaymentStatus.Confirmed
                && p.PaymentDate < dayAfter)
            .SumAsync(p => p.Amount, cancellationToken);
    }

    public Task<List<Guid>> ListStaleGatewayPaymentIdsAsync(
        DateTimeOffset createdBefore, CancellationToken cancellationToken = default) =>
        context.Payments
            .Where(p => p.Status == PaymentStatus.Pending
                && p.Method != PaymentMethod.Cash
                && p.Method != PaymentMethod.BankTransfer
                && p.CreatedAt < createdBefore)
            .OrderBy(p => p.CreatedAt)
            .Select(p => p.Id)
            .ToListAsync(cancellationToken);
}
