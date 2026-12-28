using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Domain.Leasing;

namespace BoardingHouse.Application.Services;

public class InvoiceBillingInputLoader(
    ILeaseRepository leaseRepository,
    IOrganizationSettingsRepository organizationSettingsRepository,
    IUtilityReadingRepository utilityReadingRepository,
    IInvoiceRepository invoiceRepository)
{
    // lease from ILeaseRepository.GetByIdForBillingAsync (Room, Room.Property and Tenants loaded).
    // Both lists load Service: the calculator gets those entries as Services, never through the navigation.
    public async Task<InvoiceCalculationInput> LoadAsync(
        Lease lease,
        BillingMonth month,
        DateOnly today,
        IReadOnlyList<InvoiceLine> customLines,
        decimal discountAmount,
        CancellationToken cancellationToken)
    {
        var monthReadings = await utilityReadingRepository.ListByRoomAndMonthWithImageAsync(lease.RoomId, month, cancellationToken);
        var leaseServices = await leaseRepository.ListUtilityServicesAsync(lease.Id, cancellationToken);
        var uninvoicedReadings = await utilityReadingRepository.ListUninvoicedByBilledLeaseIdAsync(lease.Id, month, cancellationToken);
        var chainIds = await leaseRepository.ListRenewalChainIdsAsync(lease.Id, cancellationToken);

        return new InvoiceCalculationInput
        {
            Lease = lease,
            Property = lease.Room!.Property!,
            Settings = await organizationSettingsRepository.GetByOrganizationIdAsync(lease.OrganizationId, cancellationToken),
            BillingMonth = month,
            Today = today,
            LeaseServices = leaseServices,
            Services = leaseServices.Select(s => s.Service!)
                .Concat(uninvoicedReadings.Select(r => r.Service!))
                .DistinctBy(s => s.Id)
                .ToDictionary(s => s.Id),
            UninvoicedReadings = uninvoicedReadings,
            MonthReadings = monthReadings.Select(r => r.Entity).ToList(),
            DepositBilledInChain = await invoiceRepository.SumLiveDepositItemsAsync(chainIds, cancellationToken),
            HasInvoiceForMonth = await invoiceRepository.ExistsLiveForLeaseMonthAsync(lease.Id, month, cancellationToken),
            CustomLines = customLines,
            DiscountAmount = discountAmount
        };
    }
}
