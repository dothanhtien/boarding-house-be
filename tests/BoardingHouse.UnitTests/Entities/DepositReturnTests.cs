using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Domain.Payments;
using BoardingHouse.UnitTests.Fixtures;

namespace BoardingHouse.UnitTests.Entities;

public class DepositReturnTests
{
    private static readonly DateTimeOffset Now = new(2026, 7, 5, 3, 0, 0, TimeSpan.Zero);
    private static readonly Guid ActorId = Guid.NewGuid();

    private static Lease EndedLease(LeaseStatus status = LeaseStatus.Terminated) =>
        TestEntities.New<Lease>(new { Id = Guid.NewGuid(), OrganizationId = Guid.NewGuid(), Status = status });

    private static DepositCollection Collected(decimal amount = 5_000_000, string? unpaidInvoiceNumber = null) =>
        new(amount, unpaidInvoiceNumber);

    private static DepositReturnDetails Details(decimal deduction = 0, string? reason = null, string? note = null) =>
        new(deduction, reason, note);

    private static decimal ToReturn(DepositReturn depositReturn) =>
        depositReturn.DepositOriginal - depositReturn.DeductionAmount;

    private static DepositReturn Open(DepositReturnDetails? details = null, DepositCollection? deposit = null) =>
        DepositReturn.Open(EndedLease(), renewalStatus: null, deposit ?? Collected(), details ?? Details(), ActorId);

    [Theory]
    [InlineData(LeaseStatus.Expired)]
    [InlineData(LeaseStatus.Terminated)]
    public void Open_EndedLease_StartsPendingWithTheCollectedDeposit(LeaseStatus status)
    {
        var lease = EndedLease(status);

        var depositReturn = DepositReturn.Open(
            lease, renewalStatus: null, Collected(), Details(500_000, "  Broken window  ", "Keys returned"), ActorId);

        Assert.Equal(lease.OrganizationId, depositReturn.OrganizationId);
        Assert.Equal(lease.Id, depositReturn.LeaseId);
        Assert.Equal(DepositReturnStatus.Pending, depositReturn.Status);
        Assert.Equal(5_000_000, depositReturn.DepositOriginal);
        Assert.Equal(500_000, depositReturn.DeductionAmount);
        Assert.Equal("Broken window", depositReturn.DeductionReason);
        Assert.Equal("Keys returned", depositReturn.Note);
        Assert.Equal(ActorId, depositReturn.CreatedBy);
        Assert.Null(depositReturn.ReturnedAmount);
    }

    [Theory]
    [InlineData(LeaseStatus.Draft)]
    [InlineData(LeaseStatus.Active)]
    public void Open_LeaseNotEnded_ThrowsConflict(LeaseStatus status)
    {
        var ex = Assert.Throws<DomainException>(() =>
            DepositReturn.Open(EndedLease(status), renewalStatus: null, Collected(), Details(), ActorId));

        Assert.Equal(DomainErrorKind.Conflict, ex.Kind);
        Assert.Equal(DepositReturn.LeaseNotEndedMessage, ex.Message);
    }

    [Theory]
    [InlineData(LeaseStatus.Active, DepositReturn.LeaseRenewedMessage)]
    [InlineData(LeaseStatus.Expired, DepositReturn.LeaseRenewedMessage)]
    [InlineData(LeaseStatus.Draft, DepositReturn.DraftRenewalMessage)]
    public void Open_RenewedLease_ThrowsConflict(LeaseStatus renewalStatus, string message)
    {
        var ex = Assert.Throws<DomainException>(() =>
            DepositReturn.Open(EndedLease(LeaseStatus.Expired), renewalStatus, Collected(), Details(), ActorId));

        Assert.Equal(DomainErrorKind.Conflict, ex.Kind);
        Assert.Equal(message, ex.Message);
    }

    [Fact]
    public void Open_DepositInvoiceNotPaid_ThrowsConflict()
    {
        var ex = Assert.Throws<DomainException>(() => Open(deposit: Collected(0, "INV-2606-0001")));

        Assert.Equal(DomainErrorKind.Conflict, ex.Kind);
        Assert.Equal(DepositReturn.DepositUnpaidMessage("INV-2606-0001"), ex.Message);
    }

    [Fact]
    public void Open_NoDepositCollected_ThrowsConflict()
    {
        var ex = Assert.Throws<DomainException>(() => Open(deposit: Collected(0)));

        Assert.Equal(DomainErrorKind.Conflict, ex.Kind);
        Assert.Equal(DepositReturn.DepositNotCollectedMessage, ex.Message);
    }

    [Theory]
    [InlineData(-1, DepositReturn.DeductionNegativeMessage)]
    [InlineData(5_000_001, DepositReturn.DeductionAboveDepositMessage)]
    public void Open_DeductionOutOfRange_Throws(decimal deduction, string message)
    {
        var ex = Assert.Throws<DomainException>(() => Open(Details(deduction, "Damage")));

        Assert.Equal(message, ex.Message);
        Assert.Equal(nameof(DepositReturn.DeductionAmount), ex.Field);
    }

    [Fact]
    public void Open_DeductionWithMoreThanTwoDecimals_Throws()
    {
        var ex = Assert.Throws<DomainException>(() => Open(Details(0.001m, "Damage")));

        Assert.Equal(Payment.AmountPrecisionMessage, ex.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public void Open_DeductionWithoutReason_Throws(string? reason)
    {
        var ex = Assert.Throws<DomainException>(() => Open(Details(100_000, reason)));

        Assert.Equal(DepositReturn.DeductionReasonRequiredMessage, ex.Message);
        Assert.Equal(nameof(DepositReturn.DeductionReason), ex.Field);
    }

    [Fact]
    public void Open_ReasonOrNoteTooLong_Throws()
    {
        var reason = Assert.Throws<DomainException>(() =>
            Open(Details(500_000, new string('a', DepositReturn.DeductionReasonMaxLength + 1))));
        var note = Assert.Throws<DomainException>(() =>
            Open(Details(note: new string('a', DepositReturn.NoteMaxLength + 1))));

        Assert.Equal(DepositReturn.DeductionReasonTooLongMessage, reason.Message);
        Assert.Equal(DepositReturn.NoteTooLongMessage, note.Message);
    }

    [Fact]
    public void Open_NoDeduction_DropsTheReasonAndBlankNote()
    {
        var depositReturn = Open(Details(0, "Nothing", "  "));

        Assert.Null(depositReturn.DeductionReason);
        Assert.Null(depositReturn.Note);
    }

    [Fact]
    public void Update_Pending_ReplacesTheDetails()
    {
        var depositReturn = Open();

        depositReturn.Update(Details(1_000_000, "Unpaid June invoice", "Agreed with the tenant"));

        Assert.Equal(1_000_000, depositReturn.DeductionAmount);
        Assert.Equal("Unpaid June invoice", depositReturn.DeductionReason);
        Assert.Equal("Agreed with the tenant", depositReturn.Note);
    }

    [Fact]
    public void Cancel_Pending_Cancels()
    {
        var depositReturn = Open();

        depositReturn.Cancel();

        Assert.Equal(DepositReturnStatus.Cancelled, depositReturn.Status);
    }

    [Fact]
    public void Complete_RecordsTheRefundAsAConfirmedPayment()
    {
        var depositReturn = Open(Details(1_500_000, "Repainting"));
        var returnedAt = Now.AddHours(-2);

        var payment = depositReturn.Complete(ToReturn(depositReturn), PaymentMethod.BankTransfer, returnedAt, " FT2607050001 ", ActorId, Now);

        Assert.Equal(DepositReturnStatus.Completed, depositReturn.Status);
        Assert.Equal(3_500_000, depositReturn.ReturnedAmount);
        Assert.Equal(DateOnly.FromDateTime(returnedAt.UtcDateTime), depositReturn.ReturnedAt);
        Assert.Equal(ActorId, depositReturn.ProcessedBy);
        Assert.NotNull(payment);
        Assert.Equal(depositReturn.Id, payment.DepositReturnId);
        Assert.Null(payment.InvoiceId);
        Assert.Equal(3_500_000, payment.Amount);
        Assert.Equal(PaymentMethod.BankTransfer, payment.Method);
        Assert.Equal(PaymentStatus.Confirmed, payment.Status);
        Assert.Equal("FT2607050001", payment.TransactionReference);
        Assert.Equal(returnedAt, payment.PaymentDate);
    }

    [Fact]
    public void Complete_WholeDepositDeducted_RecordsNoPayment()
    {
        var depositReturn = Open(Details(5_000_000, "Three months unpaid"));

        var payment = depositReturn.Complete(ToReturn(depositReturn), null, Now, null, ActorId, Now);

        Assert.Null(payment);
        Assert.Equal(DepositReturnStatus.Completed, depositReturn.Status);
        Assert.Equal(0, depositReturn.ReturnedAmount);
    }

    [Theory]
    [InlineData(PaymentMethod.Cash, null)]
    [InlineData(null, "FT2607050001")]
    public void Complete_NothingReturnedButMethodSent_Throws(PaymentMethod? method, string? transactionReference)
    {
        var depositReturn = Open(Details(5_000_000, "Three months unpaid"));

        var ex = Assert.Throws<DomainException>(() =>
            depositReturn.Complete(ToReturn(depositReturn), method, Now, transactionReference, ActorId, Now));

        Assert.Equal(DepositReturn.NothingReturnedMessage, ex.Message);
        Assert.Equal(DepositReturnStatus.Pending, depositReturn.Status);
    }

    [Fact]
    public void Complete_DeductionChangedSinceReview_ThrowsConflict()
    {
        var depositReturn = Open();
        var reviewed = ToReturn(depositReturn);
        depositReturn.Update(Details(500_000, "Broken window"));

        var ex = Assert.Throws<DomainException>(() =>
            depositReturn.Complete(reviewed, PaymentMethod.Cash, Now, null, ActorId, Now));

        Assert.Equal(DomainErrorKind.Conflict, ex.Kind);
        Assert.Equal(DepositReturn.ReturnedAmountChangedMessage, ex.Message);
        Assert.Equal(DepositReturnStatus.Pending, depositReturn.Status);
    }

    [Fact]
    public void Complete_MoneyReturnedWithoutMethod_Throws()
    {
        var depositReturn = Open();

        var ex = Assert.Throws<DomainException>(() => depositReturn.Complete(ToReturn(depositReturn), null, Now, null, ActorId, Now));

        Assert.Equal(DepositReturn.MethodRequiredMessage, ex.Message);
        Assert.Equal(DepositReturnStatus.Pending, depositReturn.Status);
    }

    [Theory]
    [InlineData(PaymentMethod.VnPay)]
    [InlineData(PaymentMethod.Momo)]
    public void Complete_GatewayMethod_Throws(PaymentMethod method)
    {
        var depositReturn = Open();

        var ex = Assert.Throws<DomainException>(() => depositReturn.Complete(ToReturn(depositReturn), method, Now, null, ActorId, Now));

        Assert.Equal(DepositReturn.MethodMessage, ex.Message);
        Assert.Equal(DepositReturnStatus.Pending, depositReturn.Status);
    }

    [Fact]
    public void Complete_ReturnedAtInTheFuture_Throws()
    {
        var depositReturn = Open();

        var ex = Assert.Throws<DomainException>(() =>
            depositReturn.Complete(ToReturn(depositReturn), PaymentMethod.Cash, Now.AddDays(1), null, ActorId, Now));

        Assert.Equal(DepositReturn.ReturnedAtInFutureMessage, ex.Message);
    }

    public static TheoryData<Action<DepositReturn>> Changes => new()
    {
        d => d.Update(Details()),
        d => d.Cancel(),
        d => d.Complete(ToReturn(d), PaymentMethod.Cash, Now, null, ActorId, Now)
    };

    [Theory]
    [MemberData(nameof(Changes))]
    public void Change_Completed_ThrowsConflict(Action<DepositReturn> change)
    {
        var depositReturn = Open();
        depositReturn.Complete(ToReturn(depositReturn), PaymentMethod.Cash, Now, null, ActorId, Now);

        var ex = Assert.Throws<DomainException>(() => change(depositReturn));

        Assert.Equal(DomainErrorKind.Conflict, ex.Kind);
        Assert.Equal(DepositReturn.NotPendingMessage, ex.Message);
    }

    [Theory]
    [MemberData(nameof(Changes))]
    public void Change_Cancelled_ThrowsConflict(Action<DepositReturn> change)
    {
        var depositReturn = Open();
        depositReturn.Cancel();

        var ex = Assert.Throws<DomainException>(() => change(depositReturn));

        Assert.Equal(DepositReturn.NotPendingMessage, ex.Message);
    }
}
