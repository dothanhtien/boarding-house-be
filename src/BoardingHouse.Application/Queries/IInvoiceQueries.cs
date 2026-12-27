using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Invoices;

namespace BoardingHouse.Application.Queries;

public interface IInvoiceQueries
{
    Task<PagedResult<InvoiceResponse>> SearchAsync(
        InvoiceListQuery query,
        Guid? organizationId,
        IReadOnlySet<Guid>? allowedOrganizationIds,
        CancellationToken cancellationToken = default);

    Task<InvoiceDetailResponse?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task<List<InvoiceReminderResponse>> ListRemindersAsync(Guid invoiceId, CancellationToken cancellationToken = default);

    Task<List<InvoiceStatusHistoryResponse>> ListStatusHistoriesAsync(
        Guid invoiceId, CancellationToken cancellationToken = default);

    Task<PagedResult<InvoiceGenerationRunResponse>> SearchGenerationRunsAsync(
        InvoiceGenerationRunListQuery query,
        Guid? organizationId,
        IReadOnlySet<Guid>? allowedOrganizationIds,
        CancellationToken cancellationToken = default);

    Task<InvoiceGenerationRunResponse?> GetGenerationRunAsync(Guid id, CancellationToken cancellationToken = default);
}
