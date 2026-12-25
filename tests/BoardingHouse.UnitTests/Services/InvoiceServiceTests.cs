using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.CurrentOrganization;
using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Invoices;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services;
using BoardingHouse.Application.Services.Tasks;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Organizations;
using BoardingHouse.Domain.Payments;
using BoardingHouse.Domain.Properties;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.UnitTests.Fixtures;

namespace BoardingHouse.UnitTests.Services;

public class InvoiceServiceTests
{
    private static readonly BillingMonth June = BillingMonth.FromFirstDay(new DateOnly(2026, 6, 1));

    private readonly Mock<ILeaseRepository> _leaseRepository = new();
    private readonly Mock<IInvoiceRepository> _invoiceRepository = new();
    private readonly Mock<IPaymentRepository> _paymentRepository = new();
    private readonly Mock<IInvoiceQueries> _invoiceQueries = new();
    private readonly Mock<IInvoiceGenerator> _invoiceGenerator = new();
    private readonly Mock<IPropertyRepository> _propertyRepository = new();
    private readonly Mock<IUnitOfWork> _unitOfWork = new();
    private readonly Mock<IOrganizationScopeAccessor> _organizationScopeAccessor = new();
    private readonly Mock<ICurrentUserAccessor> _currentUserAccessor = new();
    private readonly Mock<ICurrentOrganizationAccessor> _currentOrganizationAccessor = new();
    private readonly User _actor = TestEntities.New<User>(new
    {
        Email = "actor@test.com",
        PasswordHash = "hashed-password",
        FullName = "Actor",
        CreatedBy = SentinelActors.System
    });
    private readonly InvoiceService _invoiceService;

    private SearchCall? _search;

    private sealed record SearchCall(
        InvoiceListQuery Query, Guid? OrganizationId, IReadOnlySet<Guid>? AllowedOrganizationIds);

    public InvoiceServiceTests()
    {
        _currentUserAccessor.SetupGet(a => a.RequiredUser).Returns(_actor);
        _paymentRepository
            .Setup(r => r.ListPendingForUpdateByInvoiceIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Payment>());

        _invoiceService = new InvoiceService(
            _leaseRepository.Object,
            _invoiceRepository.Object,
            _paymentRepository.Object,
            _invoiceQueries.Object,
            new InvoiceLateFeeResolver(_propertyRepository.Object, Mock.Of<IOrganizationSettingsRepository>()),
            _invoiceGenerator.Object,
            _unitOfWork.Object,
            _organizationScopeAccessor.Object,
            _currentUserAccessor.Object,
            _currentOrganizationAccessor.Object,
            Mock.Of<ITaskSynchronizer>(),
            NullLogger<InvoiceService>.Instance);

        SetupSearchReturns(new PagedResult<InvoiceResponse> { Items = [], Page = 1, PageSize = 20, TotalItems = 0 });
    }

    private void SetupScope(OrganizationScope scope) =>
        _organizationScopeAccessor
            .Setup(a => a.GetScopeAsync(PermissionResources.Invoice, PermissionActions.Read, It.IsAny<CancellationToken>()))
            .ReturnsAsync(scope);

    private static OrganizationScope Unrestricted() => new() { IsUnrestricted = true, OrganizationIds = new HashSet<Guid>() };

    private void SetupSearchReturns(PagedResult<InvoiceResponse> result) =>
        _invoiceQueries
            .Setup(q => q.SearchAsync(
                It.IsAny<InvoiceListQuery>(), It.IsAny<Guid?>(), It.IsAny<IReadOnlySet<Guid>?>(), It.IsAny<CancellationToken>()))
            .Callback((InvoiceListQuery query, Guid? organizationId, IReadOnlySet<Guid>? allowed, CancellationToken _) =>
                _search = new SearchCall(query, organizationId, allowed))
            .ReturnsAsync(result);

    private void SetupDetailOf(Invoice invoice) =>
        _invoiceQueries
            .Setup(q => q.GetAsync(invoice.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(TestEntities.New<InvoiceDetailResponse>(new { invoice.Id }));

    private static Invoice NewInvoice(string invoiceNumber = "INV-202606-0001", params InvoiceLine[] extraLines)
    {
        var property = Property.Create(
            Guid.NewGuid(),
            new PropertyDetails("Sunrise House", null, null, null, null, null, IsActive: true, DefaultBillingDay: null, LateFeePolicy.None),
            SentinelActors.System);
        var room = TestRooms.New(propertyId: property.Id, roomNumber: "101");
        TestEntities.Set(room, new { Property = property });
        var lease = TestLeases.Active(new DateOnly(2026, 5, 1), room: room);

        InvoiceLine[] lines = [new("Rent 06/2026", 1, 3_000_000, 3_000_000, InvoiceItemSourceType.Rent, Guid.NewGuid()), .. extraLines];
        var calculation = new InvoiceCalculation
        {
            BillingMonth = June,
            DueDate = new DateOnly(2026, 6, 8),
            VatRate = 0,
            DiscountAmount = 0,
            Lines = lines,
            Totals = InvoiceTotals.Compute(lines.Select(l => (l.SourceType, l.Amount)), 0, 0, 0),
            Errors = [],
            Warnings = []
        };
        var invoice = Invoice.Create(
            calculation, property.OrganizationId, lease.Id, invoiceNumber,
            discountReason: null, notes: null, DateTimeOffset.UtcNow, SentinelActors.System);
        TestEntities.Set(invoice, new { Lease = lease });
        return invoice;
    }

    [Fact]
    public async Task GetAllAsync_RestrictedWithoutMemberships_SearchesWithEmptyAllowedSet()
    {
        SetupScope(OrganizationScope.None);

        await _invoiceService.GetAllAsync(new InvoiceListQuery());

        Assert.NotNull(_search);
        Assert.NotNull(_search.AllowedOrganizationIds);
        Assert.Empty(_search.AllowedOrganizationIds);
    }

    private Invoice SetupInvoiceForUpdate()
    {
        var invoice = NewInvoice("INV-202606-0001", InvoiceLine.Custom("Faucet repair", 1, 50_000));
        TestEntities.Set(invoice, new { DiscountAmount = 10_000m, DiscountReason = "Old reason", Notes = "Old note" });

        _unitOfWork
            .Setup(u => u.ExecuteInTransactionAsync(It.IsAny<Func<CancellationToken, Task<(Guid, Guid?)>>>(), It.IsAny<CancellationToken>()))
            .Returns((Func<CancellationToken, Task<(Guid, Guid?)>> operation, CancellationToken ct) => operation(ct));
        _invoiceRepository
            .Setup(r => r.GetAggregateForUpdateAsync(invoice.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoice);
        SetupDetailOf(invoice);
        _organizationScopeAccessor
            .Setup(a => a.GetScopeAsync(PermissionResources.Invoice, PermissionActions.Update, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Unrestricted());

        return invoice;
    }

    private void SetupPropertyLateFee(Invoice invoice, LateFeeType type, decimal value) =>
        _propertyRepository
            .Setup(r => r.GetByLeaseIdAsync(invoice.LeaseId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(TestEntities.New<Property>(new
            {
                Name = "Sunrise House",
                LateFee = new LateFeePolicy(type, value, null),
                CreatedBy = SentinelActors.System
            }));

    [Fact]
    public async Task UpdateAsync_PercentLateFee_IsChargedOnTheTotalAfterTheEdit()
    {
        var invoice = SetupInvoiceForUpdate();
        SetupPropertyLateFee(invoice, LateFeeType.Percent, 5);

        await _invoiceService.UpdateAsync(invoice.Id, new UpdateInvoiceRequest { DiscountAmount = 50_000m });

        // 5% of 3,000,000 (after the new discount), not of the total before the edit
        Assert.Equal(150_000, invoice.LateFeeAmount);
        Assert.Equal(3_150_000, invoice.TotalAmount);
    }

    private void SetupCreate(Guid leaseId)
    {
        _leaseRepository
            .Setup(r => r.GetOrganizationIdAsync(leaseId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Guid.NewGuid());
        _organizationScopeAccessor
            .Setup(a => a.GetScopeAsync(PermissionResources.Invoice, PermissionActions.Create, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Unrestricted());
    }

    private void SetupGenerateReturns(InvoiceGenerationResult result) =>
        _invoiceGenerator
            .Setup(g => g.GenerateAsync(It.IsAny<InvoiceDraft>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(result);

    [Fact]
    public async Task CreateAsync_AlreadyInvoiced_ThrowsConflict()
    {
        var leaseId = Guid.NewGuid();
        SetupCreate(leaseId);
        SetupGenerateReturns(new InvoiceGenerationResult.Skipped(
        [
            new InvoiceIssue(InvoiceIssueCode.AlreadyInvoiced, "The lease already has an invoice for 2026-06"),
            new InvoiceIssue(InvoiceIssueCode.MissingReading, "No Electricity reading has been recorded for 2026-06")
        ]));

        var ex = await Assert.ThrowsAsync<AppConflictException>(
            () => _invoiceService.CreateAsync(new CreateInvoiceRequest { LeaseId = leaseId, BillingMonth = June.FirstDay }));

        Assert.Equal("The lease already has an invoice for 2026-06", ex.Message);
    }

    [Fact]
    public async Task CreateAsync_CalculationErrors_ThrowsValidationKeyedByCamelCaseCode()
    {
        var leaseId = Guid.NewGuid();
        SetupCreate(leaseId);
        SetupGenerateReturns(new InvoiceGenerationResult.Skipped(
        [
            new InvoiceIssue(InvoiceIssueCode.MissingReading, "No Electricity reading has been recorded for 2026-06"),
            new InvoiceIssue(InvoiceIssueCode.MissingReading, "No Water reading has been recorded for 2026-06")
        ]));

        var ex = await Assert.ThrowsAsync<AppValidationException>(
            () => _invoiceService.CreateAsync(new CreateInvoiceRequest { LeaseId = leaseId, BillingMonth = June.FirstDay }));

        var messages = Assert.Single(ex.Errors!, e => e.Key == "missingReading").Value;
        Assert.Equal(2, messages.Length);
    }
}
