using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.PaymentGateways;
using BoardingHouse.Application.DTOs.Payments;
using BoardingHouse.Domain.Payments;

namespace BoardingHouse.Application.Queries;

public interface IPaymentQueries
{
    Task<PagedResult<PaymentResponse>> SearchAsync(
        PaymentListQuery query,
        Guid? organizationId,
        IReadOnlySet<Guid>? allowedOrganizationIds,
        CancellationToken cancellationToken = default);

    Task<PaymentResponse?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task<List<PaymentResponse>> ListByInvoiceAsync(Guid invoiceId, CancellationToken cancellationToken = default);

    Task<List<OrganizationPaymentGatewayResponse>> ListGatewayAccountsAsync(
        Guid organizationId, CancellationToken cancellationToken = default);

    Task<OrganizationPaymentGatewayResponse?> GetGatewayAccountAsync(
        Guid organizationId, PaymentGateway gateway, CancellationToken cancellationToken = default);
}
