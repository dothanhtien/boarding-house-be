using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.PaymentGateways;
using BoardingHouse.Application.DTOs.Payments;
using BoardingHouse.Application.Queries;
using BoardingHouse.Domain.Payments;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Infrastructure.Persistence.Listing;

namespace BoardingHouse.Infrastructure.Queries;

public class PaymentQueries(AppDbContext context) : IPaymentQueries
{
    private static readonly Dictionary<string, Expression<Func<Payment, object>>> SortableFields = new(StringComparer.OrdinalIgnoreCase)
    {
        [""] = p => p.PaymentDate,
        ["paymentDate"] = p => p.PaymentDate,
        ["amount"] = p => p.Amount,
        ["createdAt"] = p => p.CreatedAt
    };

    private static readonly Expression<Func<Payment, PaymentResponse>> ToPaymentResponse = p => new PaymentResponse
    {
        Id = p.Id,
        OrganizationId = p.Invoice!.OrganizationId,
        PropertyId = p.Invoice.Lease!.Room!.PropertyId,
        PropertyName = p.Invoice.Lease.Room.Property!.Name,
        RoomId = p.Invoice.Lease.RoomId,
        RoomNumber = p.Invoice.Lease.Room.RoomNumber,
        LeaseId = p.Invoice.LeaseId,
        LeaseCode = p.Invoice.Lease.LeaseCode,
        InvoiceId = p.Invoice.Id,
        InvoiceNumber = p.Invoice.InvoiceNumber,
        PayerUserId = p.PayerUserId,
        PayerNameOverride = p.PayerNameOverride,
        PayerName = p.PayerNameOverride ?? p.PayerUser!.FullName,
        Amount = p.Amount,
        Method = p.Method,
        Status = p.Status,
        TransactionReference = p.TransactionReference,
        PaymentDate = p.PaymentDate,
        ConfirmedBy = p.ConfirmedBy,
        ConfirmedAt = p.ConfirmedAt,
        VoidedBy = p.VoidedBy,
        VoidedAt = p.VoidedAt,
        VoidReason = p.VoidReason,
        Note = p.Note,
        CreatedBy = p.CreatedBy,
        CreatedAt = p.CreatedAt,
        UpdatedAt = p.UpdatedAt
    };

    private static readonly Expression<Func<OrganizationPaymentGateway, OrganizationPaymentGatewayResponse>> ToGatewayAccountResponse =
        g => new OrganizationPaymentGatewayResponse
        {
            Id = g.Id,
            OrganizationId = g.OrganizationId,
            Gateway = g.Gateway,
            MerchantCode = g.MerchantCode,
            AccessKey = g.AccessKey,
            IsActive = g.IsActive,
            CreatedAt = g.CreatedAt,
            UpdatedAt = g.UpdatedAt
        };

    public Task<PagedResult<PaymentResponse>> SearchAsync(
        PaymentListQuery query,
        Guid? organizationId,
        IReadOnlySet<Guid>? allowedOrganizationIds,
        CancellationToken cancellationToken = default)
    {
        var payments = Payments();

        if (organizationId is not null)
        {
            payments = payments.Where(p => p.Invoice!.OrganizationId == organizationId);
        }
        else if (allowedOrganizationIds is not null)
        {
            payments = payments.Where(p => allowedOrganizationIds.Contains(p.Invoice!.OrganizationId));
        }

        if (query.PropertyId is not null)
        {
            payments = payments.Where(p => p.Invoice!.Lease!.Room!.PropertyId == query.PropertyId);
        }

        if (query.Method is not null)
        {
            payments = payments.Where(p => p.Method == query.Method);
        }

        if (query.Status is not null)
        {
            payments = payments.Where(p => p.Status == query.Status);
        }

        if (query.From is { } from)
        {
            var paidFrom = StartOfUtcDay(from);
            payments = payments.Where(p => p.PaymentDate >= paidFrom);
        }

        if (query.To is { } to && to != DateOnly.MaxValue)
        {
            var paidBefore = StartOfUtcDay(to.AddDays(1));
            payments = payments.Where(p => p.PaymentDate < paidBefore);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = LikePattern.Contains(query.Search.Trim());
            payments = payments.Where(p =>
                EF.Functions.ILike(p.Invoice!.InvoiceNumber, pattern, LikePattern.EscapeCharacter)
                || EF.Functions.ILike(p.Invoice!.Lease!.LeaseCode, pattern, LikePattern.EscapeCharacter)
                || (p.TransactionReference != null
                    && EF.Functions.ILike(p.TransactionReference, pattern, LikePattern.EscapeCharacter)));
        }

        var sortField = SortableFields.GetValueOrDefault(query.SortBy ?? "", SortableFields[""]);

        return payments.ToPagedResultAsync(
            query, sortField, query.SortOrder, page => page.Select(ToPaymentResponse), cancellationToken);
    }

    public Task<PaymentResponse?> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
        Payments()
            .Where(p => p.Id == id)
            .Select(ToPaymentResponse)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<List<PaymentResponse>> ListByInvoiceAsync(Guid invoiceId, CancellationToken cancellationToken = default) =>
        Payments()
            .Where(p => p.InvoiceId == invoiceId)
            .OrderBy(p => p.PaymentDate)
            .ThenBy(p => p.CreatedAt)
            .ThenBy(p => p.Id)
            .Select(ToPaymentResponse)
            .ToListAsync(cancellationToken);

    public Task<List<OrganizationPaymentGatewayResponse>> ListGatewayAccountsAsync(
        Guid organizationId, CancellationToken cancellationToken = default) =>
        context.OrganizationPaymentGateways
            .Where(g => g.OrganizationId == organizationId)
            .OrderBy(g => g.Gateway)
            .Select(ToGatewayAccountResponse)
            .ToListAsync(cancellationToken);

    public Task<OrganizationPaymentGatewayResponse?> GetGatewayAccountAsync(
        Guid organizationId, PaymentGateway gateway, CancellationToken cancellationToken = default) =>
        context.OrganizationPaymentGateways
            .Where(g => g.OrganizationId == organizationId && g.Gateway == gateway)
            .Select(ToGatewayAccountResponse)
            .FirstOrDefaultAsync(cancellationToken);

    // A soft-deleted lease, room, property or payer still shows on the payments of a live invoice
    private IQueryable<Payment> Payments() =>
        context.Payments
            .IgnoreQueryFilters()
            .Where(p => p.InvoiceId != null && p.Invoice!.DeletedAt == null);

    private static DateTimeOffset StartOfUtcDay(DateOnly date) => new(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
}
