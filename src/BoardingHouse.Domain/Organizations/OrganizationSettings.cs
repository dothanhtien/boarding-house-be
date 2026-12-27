using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.VietQr;

namespace BoardingHouse.Domain.Organizations;

public class OrganizationSettings : IAggregateRoot
{
    public const int BankBinLength = 6;
    public const string VndCurrency = "VND";
    public const int MinReminderDaysBefore = 1;
    public const int MaxReminderDaysBefore = 15;
    public const string BankAccountNotConfiguredMessage = "Bank account is not configured";
    public const string VietQrCurrencyMessage = "VietQR only supports VND";
    public static readonly string ReminderDaysBeforeMessage =
        $"InvoiceReminderDaysBefore must be between {MinReminderDaysBefore} and {MaxReminderDaysBefore}";

    public Guid OrganizationId { get; private set; }
    public Organization? Organization { get; private set; }

    public int? DefaultBillingDay { get; private set; }
    private LateFeeType? _lateFeeType;
    private decimal? _lateFeeValue;
    private int? _lateFeeGraceDays;

    public LateFeePolicy LateFee
    {
        get => new(_lateFeeType, _lateFeeValue, _lateFeeGraceDays);
        private set => (_lateFeeType, _lateFeeValue, _lateFeeGraceDays) = (value.Type, value.Value, value.GraceDays);
    }

    public decimal? VatRate { get; private set; }
    public string Currency { get; private set; } = VndCurrency;

    public bool AutoGenerateInvoices { get; private set; }
    public bool AutoSendInvoices { get; private set; }

    // Null = no reminder
    public int? InvoiceReminderDaysBefore { get; private set; }

    public string? BankAccountNumber { get; private set; }
    public string? BankName { get; private set; }
    public string? BankAccountName { get; private set; }
    public string? BankBin { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }
    public Guid? UpdatedBy { get; private set; }

    public OrganizationSettingsDetails Details =>
        new(
            DefaultBillingDay, LateFee, VatRate, BankAccountNumber, BankName, BankAccountName, AutoGenerateInvoices, BankBin,
            AutoSendInvoices, InvoiceReminderDaysBefore);

    private OrganizationSettings() { }

    public static OrganizationSettings DefaultsFor(Guid organizationId) => new() { OrganizationId = organizationId };

    public void Update(OrganizationSettingsDetails details, Guid updatedBy, DateTimeOffset now)
    {
        BillingDayRule.EnsureValid(details.DefaultBillingDay, nameof(DefaultBillingDay));

        if (details.VatRate is < 0 or > 100)
        {
            throw new DomainException("VatRate must be between 0 and 100");
        }

        if (details.InvoiceReminderDaysBefore is < MinReminderDaysBefore or > MaxReminderDaysBefore)
        {
            throw new DomainException(ReminderDaysBeforeMessage, field: nameof(InvoiceReminderDaysBefore));
        }

        if (details.BankBin is not null)
        {
            if (VietQrBanks.Find(details.BankBin) is null)
            {
                throw new DomainException(VietQrBanks.UnknownBinMessage, field: nameof(BankBin));
            }

            if (!VietQrPayload.IsValidAccountNumber(details.BankAccountNumber))
            {
                throw new DomainException(VietQrPayload.InvalidAccountNumberMessage, field: nameof(BankAccountNumber));
            }
        }

        DefaultBillingDay = details.DefaultBillingDay;
        LateFee = details.LateFee;
        VatRate = details.VatRate;
        BankAccountNumber = details.BankAccountNumber;
        BankName = details.BankName;
        BankAccountName = details.BankAccountName;
        BankBin = details.BankBin;
        AutoGenerateInvoices = details.AutoGenerateInvoices;
        AutoSendInvoices = details.AutoSendInvoices;
        InvoiceReminderDaysBefore = details.InvoiceReminderDaysBefore;
        UpdatedAt = now;
        UpdatedBy = updatedBy;
    }

    public VietQrAccount GetVietQrAccount()
    {
        if (BankAccountNumber is null || BankBin is null || VietQrBanks.Find(BankBin) is not { } bank)
        {
            throw DomainException.Conflict(BankAccountNotConfiguredMessage);
        }

        if (Currency != VndCurrency)
        {
            throw DomainException.Conflict(VietQrCurrencyMessage);
        }

        return new VietQrAccount(bank, BankAccountNumber, BankAccountName);
    }
}
