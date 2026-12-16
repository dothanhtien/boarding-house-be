using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Leasing;

namespace BoardingHouse.Domain.Payments;

public class DepositReturn : AuditableEntity, IAggregateRoot
{
    public const int DeductionReasonMaxLength = 1000;
    public const int NoteMaxLength = 2000;

    public const string LeaseNotEndedMessage = "The deposit is returned once the lease has ended";
    public const string LeaseRenewedMessage =
        "The lease was renewed: its deposit moved to the renewal and is returned when the last lease of the chain ends";
    public const string DraftRenewalMessage =
        "The lease has a draft renewal: delete it, or activate it and return the deposit when the renewal ends";
    public const string RenewedAfterReturnMessage =
        "The deposit of this lease has a pending or completed deposit return: a lease is renewed only before it";
    public const string AlreadyOpenMessage = "This lease already has a pending or completed deposit return";
    public const string DepositReturnedMessage =
        "The deposit on this invoice has a pending or completed deposit return: its payments cannot be voided";
    public const string DepositNotCollectedMessage = "Deposit has not been collected";
    public const string NotPendingMessage = "Only a pending deposit return can be changed";
    public const string DeductionNegativeMessage = "DeductionAmount must not be negative";
    public const string DeductionAboveDepositMessage = "DeductionAmount must not exceed the collected deposit";
    public const string DeductionReasonRequiredMessage = "DeductionReason is required when DeductionAmount is greater than 0";
    public const string MethodMessage = "Method must be cash or bankTransfer";
    public const string ReturnedAmountChangedMessage =
        "The deduction changed since this return was reviewed: check the amount to return again";
    public const string MethodRequiredMessage = "Method is required when part of the deposit is returned";
    public const string NothingReturnedMessage =
        "Nothing is returned: Method and TransactionReference must be empty when the deduction takes the whole deposit";
    public const string ReturnedAtInFutureMessage = "ReturnedAt must not be in the future";
    public static readonly string DeductionReasonTooLongMessage =
        $"DeductionReason must not exceed {DeductionReasonMaxLength} characters";
    public static readonly string NoteTooLongMessage = $"Note must not exceed {NoteMaxLength} characters";

    public Guid OrganizationId { get; private set; }

    public Guid LeaseId { get; private set; }
    public Lease? Lease { get; private set; }

    public DepositReturnStatus Status { get; private set; } = DepositReturnStatus.Pending;

    public decimal DepositOriginal { get; private set; }
    public decimal DeductionAmount { get; private set; }
    public string? DeductionReason { get; private set; }

    public decimal? ReturnedAmount { get; private set; }
    public DateOnly? ReturnedAt { get; private set; }
    public Guid? ProcessedBy { get; private set; }

    public string? Note { get; private set; }

    public DepositReturnDetails Details => new(DeductionAmount, DeductionReason, Note);

    private DepositReturn() { }

    public static string DepositUnpaidMessage(string invoiceNumber) =>
        $"The deposit on invoice {invoiceNumber} is not paid in full yet: record its payment first";

    public static DepositReturn Open(
        Lease lease,
        LeaseStatus? renewalStatus,
        DepositCollection deposit,
        DepositReturnDetails details,
        Guid createdBy)
    {
        if (lease.Status is not (LeaseStatus.Expired or LeaseStatus.Terminated))
        {
            throw DomainException.Conflict(LeaseNotEndedMessage);
        }

        if (renewalStatus is not null)
        {
            throw DomainException.Conflict(
                renewalStatus == LeaseStatus.Draft ? DraftRenewalMessage : LeaseRenewedMessage);
        }

        if (deposit.UnpaidInvoiceNumber is { } invoiceNumber)
        {
            throw DomainException.Conflict(DepositUnpaidMessage(invoiceNumber));
        }

        if (deposit.Collected <= 0)
        {
            throw DomainException.Conflict(DepositNotCollectedMessage);
        }

        var depositReturn = new DepositReturn
        {
            OrganizationId = lease.OrganizationId,
            LeaseId = lease.Id,
            DepositOriginal = deposit.Collected,
            CreatedBy = createdBy
        };
        depositReturn.Apply(details);

        return depositReturn;
    }

    public void Update(DepositReturnDetails details)
    {
        EnsurePending();
        Apply(details);
    }

    public void Cancel()
    {
        EnsurePending();
        Status = DepositReturnStatus.Cancelled;
    }

    // Null when the deduction takes the whole deposit: a payment of 0 is not a payment (ck_payments_amount)
    // expectedReturnedAmount is what the caller reviewed and paid out: staff may change the deduction until completion
    public Payment? Complete(
        decimal expectedReturnedAmount,
        PaymentMethod? method,
        DateTimeOffset returnedAt,
        string? transactionReference,
        Guid processedBy,
        DateTimeOffset now)
    {
        EnsurePending();

        var returnedAmount = DepositOriginal - DeductionAmount;

        if (expectedReturnedAmount != returnedAmount)
        {
            throw DomainException.Conflict(ReturnedAmountChangedMessage);
        }

        if (returnedAmount == 0 && (method is not null || !string.IsNullOrWhiteSpace(transactionReference)))
        {
            throw new DomainException(NothingReturnedMessage, field: "Method");
        }

        if (returnedAmount > 0 && method is null)
        {
            throw new DomainException(MethodRequiredMessage, field: "Method");
        }

        if (method is { } m && Payment.IsGatewayMethod(m))
        {
            throw new DomainException(MethodMessage, field: "Method");
        }

        if (returnedAt > now + Payment.MaxClockSkew)
        {
            throw new DomainException(ReturnedAtInFutureMessage);
        }

        var payment = returnedAmount > 0
            ? Payment.ForDepositReturn(
                Id,
                new PaymentDetails(returnedAmount, method!.Value, returnedAt, null, null, transactionReference, Note: null),
                processedBy,
                now)
            : null;
        payment?.ConfirmByStaff(processedBy, now);

        Status = DepositReturnStatus.Completed;
        ReturnedAmount = returnedAmount;
        ReturnedAt = DateOnly.FromDateTime(returnedAt.UtcDateTime);
        ProcessedBy = processedBy;

        return payment;
    }

    private void EnsurePending()
    {
        if (Status != DepositReturnStatus.Pending)
        {
            throw DomainException.Conflict(NotPendingMessage);
        }
    }

    private void Apply(DepositReturnDetails details)
    {
        if (details.DeductionAmount < 0)
        {
            throw new DomainException(DeductionNegativeMessage, field: nameof(DeductionAmount));
        }

        if (details.DeductionAmount > DepositOriginal)
        {
            throw new DomainException(DeductionAboveDepositMessage, field: nameof(DeductionAmount));
        }

        if (decimal.Round(details.DeductionAmount, 2) != details.DeductionAmount)
        {
            throw new DomainException(Payment.AmountPrecisionMessage, field: nameof(DeductionAmount));
        }

        if (details.DeductionAmount > 0 && string.IsNullOrWhiteSpace(details.DeductionReason))
        {
            throw new DomainException(DeductionReasonRequiredMessage, field: nameof(DeductionReason));
        }

        if (details.DeductionReason?.Trim().Length > DeductionReasonMaxLength)
        {
            throw new DomainException(DeductionReasonTooLongMessage, field: nameof(DeductionReason));
        }

        if (details.Note?.Length > NoteMaxLength)
        {
            throw new DomainException(NoteTooLongMessage, field: nameof(Note));
        }

        DeductionAmount = details.DeductionAmount;
        DeductionReason = details.DeductionAmount > 0 ? details.DeductionReason!.Trim() : null;
        Note = string.IsNullOrWhiteSpace(details.Note) ? null : details.Note;
    }
}
