using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.CurrentOrganization;
using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Invoices;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services.Tasks;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Tasks;

namespace BoardingHouse.Application.Services;

public class InvoiceGenerationService(
    IPropertyRepository propertyRepository,
    ILeaseRepository leaseRepository,
    IInvoiceQueries invoiceQueries,
    IInvoiceGenerator invoiceGenerator,
    IOrganizationScopeAccessor organizationScopeAccessor,
    ICurrentUserAccessor currentUserAccessor,
    ICurrentOrganizationAccessor currentOrganizationAccessor,
    ITaskSynchronizer taskSynchronizer) : IInvoiceGenerationService
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    public async Task<InvoiceGenerationRunResponse> GenerateForPropertyAsync(
        Guid propertyId, GenerateInvoicesRequest request, CancellationToken cancellationToken = default)
    {
        var organizationId = await propertyRepository.GetOrganizationIdAsync(propertyId, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.Property(propertyId));

        await organizationScopeAccessor.EnsureScopeAsync(
            organizationId,
            PermissionResources.Invoice,
            PermissionActions.Create,
            NotFoundMessages.Property(propertyId),
            cancellationToken);

        var month = BillingMonth.FromFirstDay(request.BillingMonth!.Value);
        var leases = await leaseRepository.ListToBillByPropertyAsync(propertyId, month, cancellationToken);

        var run = await invoiceGenerator.GenerateAllAsync(
            organizationId, propertyId, month, Today, leases, currentUserAccessor.RequiredUser.Id, cancellationToken);

        await taskSynchronizer.TrySyncAsync(organizationId, TaskKinds.MissingUtilityReading);

        return await invoiceQueries.GetGenerationRunAsync(run.Id, cancellationToken)
            ?? throw new InvalidOperationException($"Invoice generation run '{run.Id}' was not saved");
    }

    public async Task<PagedResult<InvoiceGenerationRunResponse>> GetRunsAsync(
        InvoiceGenerationRunListQuery query, CancellationToken cancellationToken = default)
    {
        var organizationId = query.OrganizationId ?? currentOrganizationAccessor.OrganizationId;

        var scope = await organizationScopeAccessor.GetScopeAsync(
            PermissionResources.Invoice, PermissionActions.Read, cancellationToken);

        if (organizationId is not null)
        {
            scope.EnsureAllows(organizationId.Value);
        }

        var allowedOrganizationIds = organizationId is null && !scope.IsUnrestricted ? scope.OrganizationIds : null;

        return await invoiceQueries.SearchGenerationRunsAsync(query, organizationId, allowedOrganizationIds, cancellationToken);
    }
}
