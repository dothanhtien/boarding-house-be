using BoardingHouse.Domain.Organizations;

namespace BoardingHouse.Application.DTOs.Organizations;

public record OrganizationSettingsResponse
{
    public required Guid OrganizationId { get; init; }
    public int? DefaultBillingDay { get; init; }
    public LateFeeType? LateFeeType { get; init; }
    public decimal? LateFeeValue { get; init; }
    public int? LateFeeGraceDays { get; init; }
    public decimal? VatRate { get; init; }
    public string? Currency { get; init; }
    public string? BankAccountNumber { get; init; }
    public string? BankName { get; init; }
    public string? BankAccountName { get; init; }
    public string? BankBin { get; init; }
    public bool AutoGenerateInvoices { get; init; }
    public bool AutoSendInvoices { get; init; }
    public int? InvoiceReminderDaysBefore { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }
}
