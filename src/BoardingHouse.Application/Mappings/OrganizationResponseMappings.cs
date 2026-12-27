using System.Linq.Expressions;
using BoardingHouse.Application.DTOs.Organizations;
using BoardingHouse.Domain.Organizations;

namespace BoardingHouse.Application.Mappings;

public static class OrganizationResponseMappings
{
    // One mapping for both sides: IOrganizationQueries projects with it, a service maps the one it just created
    public static readonly Expression<Func<Organization, OrganizationResponse>> Projection = o => new OrganizationResponse
    {
        Id = o.Id,
        Name = o.Name,
        TaxCode = o.TaxCode,
        Phone = o.Phone,
        Email = o.Email,
        Province = o.Province,
        District = o.District,
        Ward = o.Ward,
        Address = o.Address,
        IsActive = o.IsActive,
        CreatedAt = o.CreatedAt,
        UpdatedAt = o.UpdatedAt
    };

    private static readonly Func<Organization, OrganizationResponse> Map = Projection.Compile();

    public static OrganizationResponse ToResponse(this Organization organization) => Map(organization);

    public static OrganizationSettingsResponse ToResponse(this OrganizationSettings settings) => new()
    {
        OrganizationId = settings.OrganizationId,
        DefaultBillingDay = settings.DefaultBillingDay,
        LateFeeType = settings.LateFee.Type,
        LateFeeValue = settings.LateFee.Value,
        LateFeeGraceDays = settings.LateFee.GraceDays,
        VatRate = settings.VatRate,
        Currency = settings.Currency,
        BankAccountNumber = settings.BankAccountNumber,
        BankName = settings.BankName,
        BankAccountName = settings.BankAccountName,
        BankBin = settings.BankBin,
        AutoGenerateInvoices = settings.AutoGenerateInvoices,
        AutoSendInvoices = settings.AutoSendInvoices,
        InvoiceReminderDaysBefore = settings.InvoiceReminderDaysBefore,
        UpdatedAt = settings.UpdatedAt
    };
}
