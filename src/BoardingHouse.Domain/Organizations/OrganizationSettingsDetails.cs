namespace BoardingHouse.Domain.Organizations;

public sealed record OrganizationSettingsDetails(
    int? DefaultBillingDay,
    LateFeePolicy LateFee,
    decimal? VatRate,
    string? BankAccountNumber,
    string? BankName,
    string? BankAccountName,
    bool AutoGenerateInvoices,
    string? BankBin,
    bool AutoSendInvoices,
    int? InvoiceReminderDaysBefore);
