using BoardingHouse.Application.Events;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Organizations;
using BoardingHouse.Domain.Payments;
using BoardingHouse.Domain.Invoicing;
using Moq;

namespace BoardingHouse.UnitTests.Events;

public class InvoicePaymentHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 2, 3, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly DueDate = new(2026, 6, 10);
    private static readonly Guid ActorId = Guid.NewGuid();

    private readonly Mock<IInvoiceRepository> _invoiceRepository = new();
    private readonly InvoicePaymentHandler _handler;

    public InvoicePaymentHandlerTests() =>
        _handler = new InvoicePaymentHandler(
            _invoiceRepository.Object,
            Mock.Of<IPaymentRepository>(),
            new InvoiceLateFeeResolver(Mock.Of<IPropertyRepository>(), Mock.Of<IOrganizationSettingsRepository>()));

    // Rent 3,000,000, no VAT, due 2026-06-10
    private Invoice SetupInvoice()
    {
        IReadOnlyList<InvoiceLine> lines = [new("Rent", 1, 3_000_000, 3_000_000, InvoiceItemSourceType.Rent, Guid.NewGuid())];
        var invoice = Invoice.Create(
            new InvoiceCalculation
            {
                BillingMonth = BillingMonth.Of(DueDate),
                DueDate = DueDate,
                VatRate = 0,
                DiscountAmount = 0,
                Lines = lines,
                Totals = InvoiceTotals.Compute(lines.Select(l => (l.SourceType, l.Amount)), 0, 0, 0),
                Errors = [],
                Warnings = []
            },
            Guid.NewGuid(), Guid.NewGuid(), "INV-TEST-0001",
            discountReason: null, notes: null, Now, SentinelActors.System);

        _invoiceRepository
            .Setup(r => r.GetAggregateForUpdateAsync(invoice.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoice);

        return invoice;
    }

    [Fact]
    public async Task PaymentConfirmed_AddsTheAmountAndRefreshesTheStatus()
    {
        var invoice = SetupInvoice();

        await _handler.HandleAsync(
            new PaymentConfirmed(Guid.NewGuid(), invoice.Id, 1_000_000, Now, ActorId, Now), CancellationToken.None);

        Assert.Equal(1_000_000, invoice.PaidAmount);
        Assert.Equal(InvoiceStatus.Partial, invoice.Status);
        var history = invoice.StatusHistories.Last();
        Assert.Equal(ActorId, history.ChangedBy);
        Assert.Equal(Now, history.ChangedAt);
    }

    [Fact]
    public async Task PaymentConfirmed_MoreThanTheRemainingAmount_ThrowsAndLeavesPaidAmount()
    {
        var invoice = SetupInvoice();

        var ex = await Assert.ThrowsAsync<DomainException>(() => _handler.HandleAsync(
            new PaymentConfirmed(Guid.NewGuid(), invoice.Id, 3_000_001, Now, ActorId, Now), CancellationToken.None));

        Assert.Equal(DomainErrorKind.Validation, ex.Kind);
        Assert.Equal(0, invoice.PaidAmount);
    }

    [Fact]
    public async Task PaymentVoided_WasConfirmed_TakesTheAmountOff()
    {
        var invoice = SetupInvoice();
        invoice.ApplyPayment(3_000_000, DueDate, 0, DueDate, LateFeePolicy.None, ActorId, Now);
        Assert.Equal(InvoiceStatus.Paid, invoice.Status);

        await _handler.HandleAsync(
            new PaymentVoided(Guid.NewGuid(), invoice.Id, 3_000_000, Now, WasConfirmed: true, ActorId, Now),
            CancellationToken.None);

        Assert.Equal(0, invoice.PaidAmount);
        Assert.Equal(InvoiceStatus.Pending, invoice.Status);
    }

    [Fact]
    public async Task PaymentConfirmed_WithoutInvoice_LoadsNothing()
    {
        await _handler.HandleAsync(new PaymentConfirmed(Guid.NewGuid(), null, 1_000, Now, null, Now), CancellationToken.None);

        _invoiceRepository.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task PaymentVoided_WhilePending_LoadsNothing()
    {
        await _handler.HandleAsync(
            new PaymentVoided(Guid.NewGuid(), Guid.NewGuid(), 1_000, Now, WasConfirmed: false, null, Now), CancellationToken.None);

        _invoiceRepository.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task PaymentConfirmed_InvoiceGone_Throws()
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => _handler.HandleAsync(
            new PaymentConfirmed(Guid.NewGuid(), Guid.NewGuid(), 1_000, Now, null, Now), CancellationToken.None));

        Assert.Contains("not found", ex.Message);
    }
}
