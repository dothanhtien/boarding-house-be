using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Payments;
using BoardingHouse.UnitTests.Fixtures;

namespace BoardingHouse.UnitTests.Entities;

public class PaymentTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 2, 3, 0, 0, TimeSpan.Zero);
    private static readonly Guid InvoiceId = Guid.NewGuid();
    private static readonly Guid ActorId = Guid.NewGuid();

    private static PaymentDetails Details(
        decimal amount = 1_000_000,
        DateTimeOffset? paymentDate = null,
        Guid? payerUserId = null,
        string? payerNameOverride = null,
        string? transactionReference = null,
        string? note = null) =>
        new(amount, PaymentMethod.BankTransfer, paymentDate ?? Now.AddDays(-1), payerUserId, payerNameOverride,
            transactionReference, note);

    private static Payment Record(PaymentDetails? details = null) =>
        Payment.ForInvoice(InvoiceId, details ?? Details(), ActorId, Now);

    [Fact]
    public void ForDepositReturn_GatewayMethod_Throws()
    {
        var ex = Assert.Throws<DomainException>(() =>
            Payment.ForDepositReturn(Guid.NewGuid(), Details() with { Method = PaymentMethod.VnPay }, ActorId, Now));

        Assert.Equal(DepositReturn.MethodMessage, ex.Message);
    }

    [Fact]
    public void ForInvoice_CopiesTheDetailsAndStartsPending()
    {
        var payerUserId = Guid.NewGuid();

        var payment = Record(Details(payerUserId: payerUserId, transactionReference: "FT2606010001", note: "Paid at the office"));

        Assert.Equal(InvoiceId, payment.InvoiceId);
        Assert.Null(payment.DepositReturnId);
        Assert.Equal(payerUserId, payment.PayerUserId);
        Assert.Null(payment.PayerNameOverride);
        Assert.Equal(1_000_000, payment.Amount);
        Assert.Equal(PaymentMethod.BankTransfer, payment.Method);
        Assert.Equal(PaymentStatus.Pending, payment.Status);
        Assert.Equal("FT2606010001", payment.TransactionReference);
        Assert.Equal(Now.AddDays(-1), payment.PaymentDate);
        Assert.Equal("Paid at the office", payment.Note);
        Assert.Equal(ActorId, payment.CreatedBy);
        Assert.Null(payment.ConfirmedAt);
        Assert.Null(payment.VoidedAt);
    }

    [Fact]
    public void ForInvoice_TrimsTheTextAndTurnsBlankIntoNull()
    {
        var payment = Record(Details(payerNameOverride: "  Tenant's mother  ", transactionReference: "   ", note: " "));

        Assert.Equal("Tenant's mother", payment.PayerNameOverride);
        Assert.Null(payment.TransactionReference);
        Assert.Null(payment.Note);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ForInvoice_AmountNotPositive_Throws(int amount)
    {
        var ex = Assert.Throws<DomainException>(() => Record(Details(amount: amount)));

        Assert.Equal(DomainErrorKind.Validation, ex.Kind);
        Assert.Equal("Amount must be greater than 0", ex.Message);
    }

    [Fact]
    public void ForInvoice_AmountWithMoreThanTwoDecimals_Throws()
    {
        var ex = Assert.Throws<DomainException>(() => Record(Details(amount: 1_000.005m)));

        Assert.Equal(Payment.AmountPrecisionMessage, ex.Message);
    }

    [Fact]
    public void ForInvoice_PaymentDateInTheFuture_Throws()
    {
        var ex = Assert.Throws<DomainException>(
            () => Record(Details(paymentDate: Now + Payment.MaxClockSkew + TimeSpan.FromSeconds(1))));

        Assert.Equal("PaymentDate must not be in the future", ex.Message);
    }

    [Fact]
    public void ForInvoice_PaymentDateWithinTheClockSkew_IsAccepted()
    {
        var payment = Record(Details(paymentDate: Now + Payment.MaxClockSkew));

        Assert.Equal(Now + Payment.MaxClockSkew, payment.PaymentDate);
    }

    [Fact]
    public void ForInvoice_PayerUserAndPayerName_Throws()
    {
        var ex = Assert.Throws<DomainException>(
            () => Record(Details(payerUserId: Guid.NewGuid(), payerNameOverride: "Walk-in")));

        Assert.Equal("Send either PayerUserId or PayerNameOverride, not both", ex.Message);
    }

    [Fact]
    public void ForInvoice_TextTooLong_Throws()
    {
        Assert.Equal(
            $"PayerNameOverride must not exceed {Payment.PayerNameOverrideMaxLength} characters",
            Assert.Throws<DomainException>(
                () => Record(Details(payerNameOverride: new string('a', Payment.PayerNameOverrideMaxLength + 1)))).Message);
        Assert.Equal(
            $"TransactionReference must not exceed {Payment.TransactionReferenceMaxLength} characters",
            Assert.Throws<DomainException>(
                () => Record(Details(transactionReference: new string('a', Payment.TransactionReferenceMaxLength + 1)))).Message);
        Assert.Equal(
            $"Note must not exceed {Payment.NoteMaxLength} characters",
            Assert.Throws<DomainException>(
                () => Record(Details(note: new string('a', Payment.NoteMaxLength + 1)))).Message);
    }

    [Fact]
    public void ConfirmByStaff_Pending_RecordsWhoAndWhenAndRaisesConfirmed()
    {
        var payment = Record();

        payment.ConfirmByStaff(ActorId, Now);

        Assert.Equal(PaymentStatus.Confirmed, payment.Status);
        Assert.Equal(ActorId, payment.ConfirmedBy);
        Assert.Equal(Now, payment.ConfirmedAt);
        Assert.Equal(
            new PaymentConfirmed(payment.Id, InvoiceId, 1_000_000, payment.PaymentDate, ActorId, Now),
            Assert.Single(payment.PullDomainEvents()));
    }

    [Fact]
    public void ConfirmByStaff_GatewayMethod_ThrowsConflict()
    {
        var payment = RecordWith(PaymentMethod.VnPay);

        var ex = Assert.Throws<DomainException>(() => payment.ConfirmByStaff(ActorId, Now));

        Assert.Equal(DomainErrorKind.Conflict, ex.Kind);
        Assert.Equal(Payment.GatewayConfirmOnlyMessage, ex.Message);
        Assert.Equal(PaymentStatus.Pending, payment.Status);
        Assert.Empty(payment.PullDomainEvents());
    }

    [Fact]
    public void ConfirmByStaff_WithoutTransactionReference_KeepsTheRecordedOne()
    {
        var payment = Record(Details(transactionReference: "FT2606010001"));

        payment.ConfirmByStaff(ActorId, Now);

        Assert.Equal("FT2606010001", payment.TransactionReference);
    }

    [Fact]
    public void ConfirmByStaff_AlreadyConfirmed_ThrowsConflictAndKeepsTheFirstConfirmation()
    {
        var payment = Record();
        payment.ConfirmByStaff(ActorId, Now);

        var ex = Assert.Throws<DomainException>(() => payment.ConfirmByStaff(Guid.NewGuid(), Now.AddMinutes(1)));

        Assert.Equal(DomainErrorKind.Conflict, ex.Kind);
        Assert.Equal("Only pending payments can be confirmed", ex.Message);
        Assert.Equal(ActorId, payment.ConfirmedBy);
        Assert.Equal(Now, payment.ConfirmedAt);
    }

    [Fact]
    public void ConfirmByStaff_Voided_ThrowsConflict()
    {
        var payment = Record();
        payment.VoidByStaff("Typed the wrong amount", ActorId, Now);

        var ex = Assert.Throws<DomainException>(() => payment.ConfirmByStaff(ActorId, Now));

        Assert.Equal(DomainErrorKind.Conflict, ex.Kind);
        Assert.Equal(PaymentStatus.Voided, payment.Status);
    }

    [Fact]
    public void ConfirmByGateway_KeepsTheTrimmedTransactionIdAndHasNoActor()
    {
        var payment = RecordWith(PaymentMethod.VnPay);

        payment.ConfirmByGateway(" 14123456 ", paidAt: null, Now);

        Assert.Equal(PaymentStatus.Confirmed, payment.Status);
        Assert.Null(payment.ConfirmedBy);
        Assert.Equal("14123456", payment.TransactionReference);
        Assert.Equal(
            new PaymentConfirmed(payment.Id, InvoiceId, 1_000_000, payment.PaymentDate, null, Now),
            Assert.Single(payment.PullDomainEvents()));
    }

    // Minutes before Now; the checkout opened 10 minutes before it
    [Theory]
    [InlineData(4, 4)]
    [InlineData(null, 0)]
    [InlineData(-5, 0)]
    [InlineData(60, 0)]
    public void ConfirmByGateway_DatesThePaymentWhenItWasPaid(int? paidMinutesAgo, int expectedMinutesAgo)
    {
        var payment = RecordWith(PaymentMethod.VnPay);
        TestEntities.Set(payment, new { PaymentDate = Now.AddMinutes(-10) });

        payment.ConfirmByGateway("14123456", paidMinutesAgo is { } minutes ? Now.AddMinutes(-minutes) : null, Now);

        Assert.Equal(Now.AddMinutes(-expectedMinutesAgo), payment.PaymentDate);
        Assert.Equal(
            payment.PaymentDate, Assert.IsType<PaymentConfirmed>(Assert.Single(payment.PullDomainEvents())).PaymentDate);
    }

    [Fact]
    public void ConfirmByGateway_TooLongTransactionId_ThrowsAndStaysPending()
    {
        var payment = RecordWith(PaymentMethod.VnPay);

        var ex = Assert.Throws<DomainException>(
            () => payment.ConfirmByGateway(new string('1', Payment.TransactionReferenceMaxLength + 1), paidAt: null, Now));

        Assert.Equal("TransactionReference must not exceed 100 characters", ex.Message);
        Assert.Equal(PaymentStatus.Pending, payment.Status);
        Assert.Empty(payment.PullDomainEvents());
    }

    [Fact]
    public void ClassifyGatewaySuccess_FollowsTheStatus()
    {
        var pending = RecordWith(PaymentMethod.VnPay);
        var confirmed = RecordWith(PaymentMethod.VnPay);
        confirmed.ConfirmByGateway("14123456", paidAt: null, Now);
        var voided = RecordWith(PaymentMethod.VnPay);
        voided.VoidIfPending(Payment.GatewayExpiredReason, voidedBy: null, Now);

        Assert.Equal(GatewaySuccessOutcome.Apply, pending.ClassifyGatewaySuccess("14123456"));
        Assert.Equal(GatewaySuccessOutcome.AlreadyApplied, confirmed.ClassifyGatewaySuccess("14123456"));
        Assert.Equal(GatewaySuccessOutcome.ConfirmedByAnotherTransaction, confirmed.ClassifyGatewaySuccess("14999999"));
        Assert.Equal(GatewaySuccessOutcome.PaidAfterVoid, voided.ClassifyGatewaySuccess("14123456"));
    }

    [Fact]
    public void VoidByStaff_Pending_RecordsTheTrimmedReasonAndRaisesVoided()
    {
        var payment = Record();

        payment.VoidByStaff("  Typed the wrong amount  ", ActorId, Now);

        Assert.Equal(PaymentStatus.Voided, payment.Status);
        Assert.Equal(ActorId, payment.VoidedBy);
        Assert.Equal(Now, payment.VoidedAt);
        Assert.Equal("Typed the wrong amount", payment.VoidReason);
        Assert.Null(payment.ConfirmedAt);
        Assert.Equal(
            new PaymentVoided(payment.Id, InvoiceId, 1_000_000, payment.PaymentDate, WasConfirmed: false, ActorId, Now),
            Assert.Single(payment.PullDomainEvents()));
    }

    [Fact]
    public void VoidByStaff_Confirmed_KeepsTheConfirmationAndSaysItWasConfirmed()
    {
        var payment = Record();
        payment.ConfirmByStaff(ActorId, Now);
        payment.PullDomainEvents();

        payment.VoidByStaff("Bounced transfer", ActorId, Now.AddDays(1));

        Assert.Equal(PaymentStatus.Voided, payment.Status);
        Assert.Equal(Now, payment.ConfirmedAt);
        Assert.Equal(Now.AddDays(1), payment.VoidedAt);
        Assert.True(Assert.IsType<PaymentVoided>(Assert.Single(payment.PullDomainEvents())).WasConfirmed);
    }

    [Fact]
    public void VoidByStaff_PendingGatewayPayment_ThrowsConflict()
    {
        var ex = Assert.Throws<DomainException>(() => RecordWith(PaymentMethod.VnPay).VoidByStaff("Reason", ActorId, Now));

        Assert.Equal(DomainErrorKind.Conflict, ex.Kind);
        Assert.Equal(Payment.GatewayPendingVoidMessage, ex.Message);
    }

    [Fact]
    public void VoidByStaff_ConfirmedGatewayPayment_Voids()
    {
        var payment = RecordWith(PaymentMethod.VnPay);
        payment.ConfirmByGateway("14123456", paidAt: null, Now);

        payment.VoidByStaff("Refunded", ActorId, Now);

        Assert.Equal(PaymentStatus.Voided, payment.Status);
    }

    [Fact]
    public void VoidByStaff_AlreadyVoided_ThrowsConflictAndKeepsTheFirstReason()
    {
        var payment = Record();
        payment.VoidByStaff("First", ActorId, Now);

        var ex = Assert.Throws<DomainException>(() => payment.VoidByStaff("Second", ActorId, Now.AddMinutes(1)));

        Assert.Equal(DomainErrorKind.Conflict, ex.Kind);
        Assert.Equal("The payment is already voided", ex.Message);
        Assert.Equal("First", payment.VoidReason);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void VoidByStaff_BlankReason_ThrowsAndLeavesItPending(string reason)
    {
        var payment = Record();

        var ex = Assert.Throws<DomainException>(() => payment.VoidByStaff(reason, ActorId, Now));

        Assert.Equal(DomainErrorKind.Validation, ex.Kind);
        Assert.Equal("Reason is required", ex.Message);
        Assert.Equal(PaymentStatus.Pending, payment.Status);
    }

    [Fact]
    public void VoidByStaff_ReasonTooLong_Throws()
    {
        var payment = Record();

        var ex = Assert.Throws<DomainException>(
            () => payment.VoidByStaff(new string('a', Payment.VoidReasonMaxLength + 1), ActorId, Now));

        Assert.Equal($"Reason must not exceed {Payment.VoidReasonMaxLength} characters", ex.Message);
    }

    [Fact]
    public void VoidIfPending_Pending_VoidsWithTheGivenActor()
    {
        var payment = RecordWith(PaymentMethod.VnPay);

        Assert.True(payment.VoidIfPending(Payment.GatewayExpiredReason, voidedBy: null, Now));

        Assert.Equal(PaymentStatus.Voided, payment.Status);
        Assert.Null(payment.VoidedBy);
        Assert.Equal(Payment.GatewayExpiredReason, payment.VoidReason);
    }

    [Fact]
    public void VoidIfPending_Confirmed_LeavesItConfirmed()
    {
        var payment = RecordWith(PaymentMethod.VnPay);
        payment.ConfirmByGateway("14123456", paidAt: null, Now);
        payment.PullDomainEvents();

        Assert.False(payment.VoidIfPending(Payment.GatewayExpiredReason, voidedBy: null, Now));

        Assert.Equal(PaymentStatus.Confirmed, payment.Status);
        Assert.Empty(payment.PullDomainEvents());
    }

    [Theory]
    [InlineData(PaymentMethod.Cash, false)]
    [InlineData(PaymentMethod.BankTransfer, false)]
    [InlineData(PaymentMethod.VnPay, true)]
    [InlineData(PaymentMethod.Momo, true)]
    [InlineData(PaymentMethod.ZaloPay, true)]
    public void IsGatewayMethod_OnlyGatewayMethods(PaymentMethod method, bool expected) =>
        Assert.Equal(expected, Payment.IsGatewayMethod(method));

    private static Payment RecordWith(PaymentMethod method) =>
        Payment.ForInvoice(InvoiceId, Details() with { Method = method }, ActorId, Now);
}
