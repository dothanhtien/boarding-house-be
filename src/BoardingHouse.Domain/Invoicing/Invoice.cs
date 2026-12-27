using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Domain.Notifications;
using BoardingHouse.Domain.Organizations;
using BoardingHouse.Domain.Payments;

namespace BoardingHouse.Domain.Invoicing;

public class Invoice : BaseEntity, IAggregateRoot
{
    public const int MaxCustomItems = 20;
    public const int InvoiceNumberMaxLength = 50;
    public const int DiscountReasonMaxLength = 255;
    public const int NotesMaxLength = 2000;
    public const int CancelReasonMaxLength = 1000;
    public const string OverdueReason = "Past due date";
    public const string CancelledMessage = "A cancelled invoice cannot take payments";
    public const string AlreadyPaidMessage = "The invoice is already paid";
    public const string NothingLeftToPayMessage = "The invoice has nothing left to pay";
    public const string NothingToSendMessage = "The invoice is cancelled or has nothing left to pay";
    public const string NoRecipientMessage = "No tenant of the invoice can receive it";
    public const decimal SettlementTolerance = 1m;

    public Guid OrganizationId { get; private set; }
    public Organization? Organization { get; private set; }

    public Guid LeaseId { get; private set; }
    public Lease? Lease { get; private set; }

    public string InvoiceNumber { get; private set; } = null!;
    public BillingMonth BillingMonth { get; private set; }
    public DateOnly DueDate { get; private set; }

    public decimal Subtotal { get; private set; }
    public decimal VatRate { get; private set; }
    public decimal VatAmount { get; private set; }
    public decimal LateFeeAmount { get; private set; }
    public decimal DiscountAmount { get; private set; }
    public string? DiscountReason { get; private set; }
    public decimal TotalAmount { get; private set; }
    public decimal PaidAmount { get; private set; }

    public InvoiceStatus Status { get; private set; } = InvoiceStatus.Pending;
    public string? Notes { get; private set; }
    public DateTimeOffset? SentAt { get; private set; }

    private readonly List<InvoiceItem> _items = [];
    private readonly List<InvoiceStatusHistory> _statusHistories = [];
    private readonly List<InvoiceReminder> _reminders = [];

    public IReadOnlyCollection<InvoiceItem> Items => _items;
    public IReadOnlyCollection<InvoiceStatusHistory> StatusHistories => _statusHistories;
    public IReadOnlyCollection<InvoiceReminder> Reminders => _reminders;

    public decimal RemainingAmount => TotalAmount - PaidAmount;

    public bool IsEditable => PaidAmount == 0 && Status is InvoiceStatus.Pending or InvoiceStatus.Overdue;

    // InvoiceFilters.AwaitingSend is its SQL counterpart: change them together
    public bool IsAwaitingSend => SentAt is null && IsPayable;

    // A fully discounted invoice starts as Pending
    private bool IsPayable =>
        Status is InvoiceStatus.Pending or InvoiceStatus.Partial or InvoiceStatus.Overdue
        && RemainingAmount >= SettlementTolerance;

    public InvoiceDetails Details => new(DiscountAmount, DiscountReason, Notes, DueDate);

    private Invoice() { }

    public static Invoice Create(
        InvoiceCalculation calculation,
        Guid organizationId,
        Guid leaseId,
        string invoiceNumber,
        string? discountReason,
        string? notes,
        DateTimeOffset now,
        Guid? createdBy)
    {
        if (!calculation.CanCreate)
        {
            throw new InvalidOperationException("An invoice cannot be created from a calculation with errors");
        }

        var details = new InvoiceDetails(calculation.DiscountAmount, discountReason, notes, calculation.DueDate);
        EnsureDetailsValid(details, calculation.BillingMonth);

        var invoice = new Invoice
        {
            OrganizationId = organizationId,
            LeaseId = leaseId,
            InvoiceNumber = invoiceNumber,
            BillingMonth = calculation.BillingMonth,
            VatRate = calculation.VatRate,
            // null = background job: the audit interceptor fills in SentinelActors.System
            CreatedBy = createdBy ?? Guid.Empty
        };

        invoice.ApplyDetails(details);
        invoice._items.AddRange(calculation.Lines.Select((line, index) => new InvoiceItem(invoice.Id, line, index, now)));
        invoice.ApplyTotals(invoice.ComputeTotals(invoice._items.Select(i => (i.SourceType, i.Amount)), details.DiscountAmount));
        invoice._statusHistories.Add(
            new InvoiceStatusHistory(invoice.Id, oldStatus: null, invoice.Status, reason: null, createdBy, now));

        return invoice;
    }

    public void Update(InvoiceDetails details, IReadOnlyList<InvoiceCustomItemChange> customItemChanges, DateTimeOffset now)
    {
        if (!IsEditable)
        {
            throw DomainException.Conflict("Only unpaid pending or overdue invoices can be edited");
        }

        EnsureDetailsValid(details, BillingMonth);

        var deletedIds = new HashSet<Guid>();
        var edits = new List<(InvoiceItem Item, string Description, decimal Quantity, decimal UnitPrice)>();

        foreach (var change in customItemChanges.Where(c => c.ItemId is not null))
        {
            var item = _items.FirstOrDefault(i => i.Id == change.ItemId)
                ?? throw DomainException.NotFound($"Invoice item '{change.ItemId}' not found");

            if (!item.IsCustom)
            {
                throw DomainException.Conflict(
                    "Only custom items can be changed — cancel the invoice and create it again to recompute the other items");
            }

            if (change.IsDeleted)
            {
                deletedIds.Add(item.Id);
                continue;
            }

            var description = change.Description ?? item.Description;
            var quantity = change.Quantity ?? item.Quantity;
            var unitPrice = change.UnitPrice ?? item.UnitPrice;
            InvoiceItem.EnsureCustomValid(description, quantity, unitPrice);
            edits.Add((item, description, quantity, unitPrice));
        }

        var nextSortOrder = _items.Count == 0 ? 0 : _items.Max(i => i.SortOrder) + 1;
        var added = customItemChanges
            .Where(c => c.ItemId is null)
            .Select((c, index) =>
            {
                InvoiceItem.EnsureCustomValid(c.Description, c.Quantity, c.UnitPrice);
                return new InvoiceItem(
                    Id, InvoiceLine.Custom(c.Description!, c.Quantity!.Value, c.UnitPrice!.Value), nextSortOrder + index, now);
            })
            .ToList();

        var remaining = _items.Where(i => !deletedIds.Contains(i.Id)).ToList();

        if (remaining.Count(i => i.IsCustom) + added.Count > MaxCustomItems)
        {
            throw new DomainException($"At most {MaxCustomItems} custom items are allowed");
        }

        if (remaining.Count + added.Count == 0)
        {
            throw new DomainException("An invoice must keep at least one item");
        }

        var finalLines = remaining
            .Select(i => edits.FirstOrDefault(e => e.Item == i) is { Item: not null } edit
                ? (i.SourceType, InvoiceLine.Custom(edit.Description, edit.Quantity, edit.UnitPrice).Amount)
                : (i.SourceType, i.Amount))
            .Concat(added.Select(i => (i.SourceType, i.Amount)));
        var totals = ComputeTotals(finalLines, details.DiscountAmount);

        if (totals.TotalAmount < 0)
        {
            throw new DomainException("The invoice total must not be negative");
        }

        ApplyDetails(details);
        _items.RemoveAll(i => deletedIds.Contains(i.Id));
        foreach (var (item, description, quantity, unitPrice) in edits)
        {
            item.ChangeCustom(description, quantity, unitPrice);
        }
        _items.AddRange(added);
        ApplyTotals(totals);
    }

    public bool RefreshStatus(DateOnly today, LateFeePolicy lateFee, Guid? changedBy, DateTimeOffset now)
    {
        if (Status == InvoiceStatus.Cancelled)
        {
            return false;
        }

        var next = ResolveStatus(today);
        if (next == Status)
        {
            return false;
        }

        if (next == InvoiceStatus.Overdue && LateFeeAmount == 0)
        {
            SetLateFee(FeeOnUnpaidAmount(lateFee, PaidAmount));
        }

        TransitionTo(next, changedBy, now, next == InvoiceStatus.Overdue ? OverdueReason : null);
        if (next == InvoiceStatus.Overdue)
        {
            Raise(new InvoiceBecameOverdue(Id));
        }

        return true;
    }

    public void Cancel(string reason, Guid changedBy, DateTimeOffset now)
    {
        if (Status == InvoiceStatus.Cancelled)
        {
            throw DomainException.Conflict("The invoice is already cancelled");
        }

        if (PaidAmount > 0)
        {
            throw DomainException.Conflict("An invoice with confirmed payments cannot be cancelled");
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new DomainException("Reason is required");
        }

        if (reason.Trim().Length > CancelReasonMaxLength)
        {
            throw new DomainException($"Reason must not exceed {CancelReasonMaxLength} characters");
        }

        TransitionTo(InvoiceStatus.Cancelled, changedBy, now, reason.Trim());
    }

    public void Send(
        IReadOnlyCollection<Guid> recipientIds,
        IReadOnlyCollection<NotificationChannel> channels,
        Guid sentBy,
        DateTimeOffset now)
    {
        if (!IsPayable)
        {
            throw DomainException.Conflict(NothingToSendMessage);
        }

        if (recipientIds.Count == 0)
        {
            throw DomainException.Conflict(NoRecipientMessage);
        }

        var isFirstTime = SentAt is null;
        SentAt ??= now;
        _reminders.AddRange(channels.Select(channel => new InvoiceReminder(Id, channel, sentBy, now)));
        Raise(new InvoiceSent(Id, recipientIds, channels, isFirstTime, now));
    }

    public Payment RecordPayment(PaymentDetails details, Guid recordedBy, DateTimeOffset now)
    {
        EnsureCanTakePayment(details.Amount);

        return Payment.ForInvoice(Id, details, recordedBy, now);
    }

    public bool CanTakePayment(decimal amount, [NotNullWhen(false)] out string? reason)
    {
        reason = PaymentRejection(amount)?.Message;
        return reason is null;
    }

    // A payment made after the due date owes the late fee first, so the fee counts in the remaining amount. One made on
    // time but confirmed late does not: the fee is only owed on what was still unpaid after DueDate, whatever the order
    // payments are confirmed in (otherPaidOnTime: the other confirmed payments made by DueDate)
    public void ApplyPayment(
        decimal amount,
        DateOnly paidOn,
        decimal otherPaidOnTime,
        DateOnly today,
        LateFeePolicy lateFee,
        Guid? changedBy,
        DateTimeOffset now,
        Guid? payerUserId = null)
    {
        var paidOnTime = paidOn <= DueDate;
        if (!paidOnTime)
        {
            RefreshStatus(today, lateFee, changedBy, now);
        }

        EnsureCanTakePayment(amount);
        PaidAmount += amount;

        // Not overdue: the fee was charged before DueDate was moved, and moving it does not waive the fee
        if (paidOnTime && Status == InvoiceStatus.Overdue)
        {
            ReduceLateFee(lateFee, otherPaidOnTime + amount);
        }

        RefreshStatus(today, lateFee, changedBy, now);
        Raise(new InvoicePaymentApplied(Id, amount, payerUserId));
    }

    public void ReversePayment(
        decimal amount,
        DateOnly paidOn,
        decimal otherPaidOnTime,
        DateOnly today,
        LateFeePolicy lateFee,
        Guid? changedBy,
        DateTimeOffset now)
    {
        if (PaidAmount < amount)
        {
            throw new InvalidOperationException(
                $"Invoice '{Id}' has paid {PaidAmount}, less than the confirmed payment voided ({amount})");
        }

        PaidAmount -= amount;

        // Gives back what this payment took off the fee. A fee of 0 is charged by RefreshStatus
        if (paidOn <= DueDate && today > DueDate && LateFeeAmount > 0)
        {
            SetLateFee(Math.Max(LateFeeAmount, FeeOnUnpaidAmount(lateFee, otherPaidOnTime)));
        }

        RefreshStatus(today, lateFee, changedBy, now);
    }

    public decimal GetAmountToRequest()
    {
        EnsureNotCancelled();

        if (Status == InvoiceStatus.Paid)
        {
            throw DomainException.Conflict(AlreadyPaidMessage);
        }

        var amount = decimal.Floor(RemainingAmount);
        return amount >= SettlementTolerance ? amount : throw DomainException.Conflict(NothingLeftToPayMessage);
    }

    public static string FormatNumber(BillingMonth month, int number) =>
        string.Create(CultureInfo.InvariantCulture, $"INV-{month.FirstDay:yyyyMM}-{number:D4}");

    private static void EnsureDetailsValid(InvoiceDetails details, BillingMonth billingMonth)
    {
        if (details.DiscountAmount < 0)
        {
            throw new DomainException("DiscountAmount must not be negative");
        }

        if (details.DiscountAmount > 0 && string.IsNullOrWhiteSpace(details.DiscountReason))
        {
            throw new DomainException("DiscountReason is required when DiscountAmount is greater than 0");
        }

        if (details.DiscountReason?.Trim().Length > DiscountReasonMaxLength)
        {
            throw new DomainException($"DiscountReason must not exceed {DiscountReasonMaxLength} characters");
        }

        if (details.Notes?.Length > NotesMaxLength)
        {
            throw new DomainException($"Notes must not exceed {NotesMaxLength} characters");
        }

        if (details.DueDate < billingMonth.FirstDay)
        {
            throw new DomainException("DueDate must not be before the billing month");
        }
    }

    private void EnsureCanTakePayment(decimal amount)
    {
        if (PaymentRejection(amount) is { } rejection)
        {
            throw rejection;
        }
    }

    private DomainException? PaymentRejection(decimal amount)
    {
        if (Status == InvoiceStatus.Cancelled)
        {
            return DomainException.Conflict(CancelledMessage);
        }

        return amount > RemainingAmount
            ? new DomainException(string.Create(
                CultureInfo.InvariantCulture,
                $"Amount must not exceed the remaining amount of the invoice ({RemainingAmount:0.##})"))
            : null;
    }

    private void EnsureNotCancelled()
    {
        if (Status == InvoiceStatus.Cancelled)
        {
            throw DomainException.Conflict(CancelledMessage);
        }
    }

    private void ApplyDetails(InvoiceDetails details)
    {
        DiscountAmount = details.DiscountAmount;
        DiscountReason = details.DiscountAmount > 0 ? details.DiscountReason!.Trim() : null;
        Notes = string.IsNullOrWhiteSpace(details.Notes) ? null : details.Notes;
        DueDate = details.DueDate;
    }

    private InvoiceTotals ComputeTotals(
        IEnumerable<(InvoiceItemSourceType SourceType, decimal Amount)> lines, decimal discountAmount) =>
        InvoiceTotals.Compute(lines, VatRate, LateFeeAmount, discountAmount);

    private void ApplyTotals(InvoiceTotals totals)
    {
        Subtotal = totals.Subtotal;
        VatAmount = totals.VatAmount;
        TotalAmount = totals.TotalAmount;
    }

    // No fee on the deposit. Payments cover it first: the rent only starts to be paid once the deposit is settled
    private decimal FeeOnUnpaidAmount(LateFeePolicy lateFee, decimal paidOnTime)
    {
        var withoutFee = TotalAmount - LateFeeAmount;
        var deposit = _items.Where(i => i.SourceType == InvoiceItemSourceType.Deposit).Sum(i => i.Amount);
        var unpaid = Math.Min(withoutFee - paidOnTime, withoutFee - deposit);

        return unpaid < SettlementTolerance ? 0 : lateFee.FeeFor(unpaid);
    }

    // Never above the fee already charged (the policy may have changed), nor below what was already paid of it
    private void ReduceLateFee(LateFeePolicy lateFee, decimal paidOnTime)
    {
        var alreadyPaid = Math.Max(0, PaidAmount - (TotalAmount - LateFeeAmount));
        SetLateFee(Math.Max(alreadyPaid, Math.Min(LateFeeAmount, FeeOnUnpaidAmount(lateFee, paidOnTime))));
    }

    private void SetLateFee(decimal amount)
    {
        TotalAmount += amount - LateFeeAmount;
        LateFeeAmount = amount;
    }

    private InvoiceStatus ResolveStatus(DateOnly today)
    {
        if (RemainingAmount < SettlementTolerance)
        {
            return InvoiceStatus.Paid;
        }

        if (today > DueDate)
        {
            return InvoiceStatus.Overdue;
        }

        if (PaidAmount > 0)
        {
            return InvoiceStatus.Partial;
        }

        return InvoiceStatus.Pending;
    }

    private void TransitionTo(InvoiceStatus next, Guid? changedBy, DateTimeOffset now, string? reason)
    {
        _statusHistories.Add(new InvoiceStatusHistory(Id, Status, next, reason, changedBy, now));
        Status = next;
    }
}
