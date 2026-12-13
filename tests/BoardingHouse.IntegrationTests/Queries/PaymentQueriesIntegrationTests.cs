using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.DTOs.Payments;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Payments;
using BoardingHouse.Infrastructure.Queries;
using BoardingHouse.IntegrationTests.Fixtures;

namespace BoardingHouse.IntegrationTests.Queries;

public class PaymentQueriesIntegrationTests(PostgresContainerFixture fixture)
    : IClassFixture<PostgresContainerFixture>, IAsyncLifetime
{
    public Task InitializeAsync() => fixture.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task GetAsync_ProjectsInvoiceLeaseRoomPropertyAndPayer()
    {
        var (invoiceId, staffId, tenantId) = await SeedInvoiceAsync();
        var paymentId = await InsertAsync(NewPayment(invoiceId, staffId, tenantId));

        await using var context = fixture.CreateContext();
        var payment = await new PaymentQueries(context).GetAsync(paymentId);

        Assert.NotNull(payment);
        Assert.Equal(invoiceId, payment.InvoiceId);
        Assert.Equal("INV-2026-11-0001", payment.InvoiceNumber);
        Assert.Equal("HD-001", payment.LeaseCode);
        Assert.Equal("101", payment.RoomNumber);
        Assert.Equal("Property", payment.PropertyName);
        Assert.Equal(tenantId, payment.PayerUserId);
        Assert.Equal("Tenant", payment.PayerName);
        Assert.Equal(500_000, payment.Amount);
        Assert.Equal(PaymentStatus.Pending, payment.Status);
        Assert.Equal(staffId, payment.CreatedBy);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    [Fact]
    public async Task GetAsync_WalkInPayer_UsesTheOverrideAsPayerName()
    {
        var (invoiceId, staffId, _) = await SeedInvoiceAsync();
        var paymentId = await InsertAsync(NewPayment(invoiceId, staffId, payerNameOverride: "Tenant's mother"));

        await using var context = fixture.CreateContext();
        var payment = await new PaymentQueries(context).GetAsync(paymentId);

        Assert.NotNull(payment);
        Assert.Null(payment.PayerUserId);
        Assert.Equal("Tenant's mother", payment.PayerNameOverride);
        Assert.Equal("Tenant's mother", payment.PayerName);
    }

    [Fact]
    public async Task GetAsync_NoPayer_LeavesPayerNameNull()
    {
        var (invoiceId, staffId, _) = await SeedInvoiceAsync();
        var paymentId = await InsertAsync(NewPayment(invoiceId, staffId));

        await using var context = fixture.CreateContext();
        var payment = await new PaymentQueries(context).GetAsync(paymentId);

        Assert.NotNull(payment);
        Assert.Null(payment.PayerName);
    }

    [Fact]
    public async Task GetAsync_UnknownPayment_ReturnsNull()
    {
        await SeedInvoiceAsync();

        await using var context = fixture.CreateContext();

        Assert.Null(await new PaymentQueries(context).GetAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task GetAsync_SoftDeletedInvoice_ReturnsNull()
    {
        var (invoiceId, staffId, _) = await SeedInvoiceAsync();
        var paymentId = await InsertAsync(NewPayment(invoiceId, staffId));
        await SoftDeleteAsync("invoices", invoiceId);

        await using var context = fixture.CreateContext();

        Assert.Null(await new PaymentQueries(context).GetAsync(paymentId));
    }

    // An old payment still shows where it came from after its lease / room / property / payer is soft-deleted
    [Fact]
    public async Task GetAsync_SoftDeletedLeaseRoomPropertyAndPayer_AreStillShown()
    {
        var (invoiceId, staffId, tenantId) = await SeedInvoiceAsync();
        var paymentId = await InsertAsync(NewPayment(invoiceId, staffId, tenantId));
        Guid leaseId, roomId, propertyId;
        await using (var context = fixture.CreateContext())
        {
            var lease = await context.Leases.Include(l => l.Room).SingleAsync();
            (leaseId, roomId, propertyId) = (lease.Id, lease.RoomId, lease.Room!.PropertyId);
        }
        await SoftDeleteAsync("leases", leaseId);
        await SoftDeleteAsync("rooms", roomId);
        await SoftDeleteAsync("properties", propertyId);
        await SoftDeleteAsync("users", tenantId);

        await using var readContext = fixture.CreateContext();
        var payment = await new PaymentQueries(readContext).GetAsync(paymentId);

        Assert.NotNull(payment);
        Assert.Equal("HD-001", payment.LeaseCode);
        Assert.Equal("101", payment.RoomNumber);
        Assert.Equal("Property", payment.PropertyName);
        Assert.Equal("Tenant", payment.PayerName);
    }

    // Same payment date → the one recorded first; ids are chosen so that ordering by id alone would flip them
    [Fact]
    public async Task ListByInvoiceAsync_ReturnsEveryPaymentOfTheInvoice_ByPaymentDateThenCreatedAt()
    {
        var (invoiceId, staffId, tenantId) = await SeedInvoiceAsync();
        var (otherInvoiceId, otherStaffId, _) = await SeedInvoiceAsync();
        var sameDay = DateTimeOffset.UtcNow.AddDays(-1);
        var latest = await InsertAsync(NewPayment(invoiceId, staffId, tenantId, DateTimeOffset.UtcNow.AddHours(-1)));
        var recordedFirst = await InsertAsync(TestEntities.Set(
            NewPayment(invoiceId, staffId, paymentDate: sameDay),
            new { Id = Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff") }));
        var recordedSecond = await InsertAsync(TestEntities.Set(
            NewPayment(invoiceId, staffId, paymentDate: sameDay),
            new { Id = Guid.Parse("00000000-0000-0000-0000-000000000001") }));
        var voided = NewPayment(invoiceId, staffId, paymentDate: DateTimeOffset.UtcNow.AddDays(-3));
        voided.VoidByStaff("Typed the wrong amount", staffId, DateTimeOffset.UtcNow);
        await InsertAsync(voided);
        await InsertAsync(NewPayment(otherInvoiceId, otherStaffId));

        await using var context = fixture.CreateContext();
        var payments = await new PaymentQueries(context).ListByInvoiceAsync(invoiceId);

        Assert.Equal([voided.Id, recordedFirst, recordedSecond, latest], payments.Select(p => p.Id));
        Assert.All(payments, p => Assert.Equal("INV-2026-11-0001", p.InvoiceNumber));
        Assert.Equal("Tenant", payments[^1].PayerName);
    }

    [Fact]
    public async Task ListByInvoiceAsync_SoftDeletedInvoice_ReturnsEmpty()
    {
        var (invoiceId, staffId, _) = await SeedInvoiceAsync();
        await InsertAsync(NewPayment(invoiceId, staffId));
        await SoftDeleteAsync("invoices", invoiceId);

        await using var context = fixture.CreateContext();

        Assert.Empty(await new PaymentQueries(context).ListByInvoiceAsync(invoiceId));
    }

    [Fact]
    public async Task SearchAsync_SkipsPaymentsOfSoftDeletedInvoices()
    {
        var (deletedInvoiceId, staffId, _) = await SeedInvoiceAsync();
        var (invoiceId, otherStaffId, _) = await SeedInvoiceAsync();
        await InsertAsync(NewPayment(deletedInvoiceId, staffId));
        var kept = await InsertAsync(NewPayment(invoiceId, otherStaffId));
        await SoftDeleteAsync("invoices", deletedInvoiceId);

        await using var context = fixture.CreateContext();
        var result = await new PaymentQueries(context).SearchAsync(
            new PaymentListQuery(), organizationId: null, allowedOrganizationIds: null);

        Assert.Equal([kept], result.Items.Select(p => p.Id));
        Assert.Equal(1, result.TotalItems);
    }

    [Fact]
    public async Task SearchAsync_AllowedOrganizations_ReturnsOnlyTheirPayments()
    {
        var (invoiceId, staffId, _) = await SeedInvoiceAsync();
        var (otherInvoiceId, otherStaffId, _) = await SeedInvoiceAsync();
        var kept = await InsertAsync(NewPayment(invoiceId, staffId));
        await InsertAsync(NewPayment(otherInvoiceId, otherStaffId));
        await using var context = fixture.CreateContext();
        var organizationId = await context.Invoices.Where(i => i.Id == invoiceId).Select(i => i.OrganizationId).SingleAsync();

        var result = await new PaymentQueries(context).SearchAsync(
            new PaymentListQuery(), organizationId: null, allowedOrganizationIds: new HashSet<Guid> { organizationId });

        Assert.Equal([kept], result.Items.Select(p => p.Id));
        Assert.All(result.Items, p => Assert.Equal(organizationId, p.OrganizationId));
    }

    // From/To are whole UTC days: [From 00:00, To + 1 day 00:00); To = DateOnly.MaxValue has no next day, so no upper bound
    [Fact]
    public async Task SearchAsync_FromAndTo_AreAHalfOpenRangeOfUtcDays()
    {
        var (invoiceId, staffId, _) = await SeedInvoiceAsync();
        var day = new DateTimeOffset(2026, 6, 30, 0, 0, 0, TimeSpan.Zero);
        var lastMoment = await InsertAsync(NewPayment(invoiceId, staffId, paymentDate: day.AddDays(1).AddTicks(-10)));
        await InsertAsync(NewPayment(invoiceId, staffId, paymentDate: day.AddDays(1)));
        await InsertAsync(NewPayment(invoiceId, staffId, paymentDate: day.AddTicks(-10)));
        await using var context = fixture.CreateContext();
        var queries = new PaymentQueries(context);

        var june30 = await queries.SearchAsync(
            new PaymentListQuery { From = new DateOnly(2026, 6, 30), To = new DateOnly(2026, 6, 30) }, null, null);
        var fromJune30 = await queries.SearchAsync(
            new PaymentListQuery { From = new DateOnly(2026, 6, 30), To = DateOnly.MaxValue }, null, null);

        Assert.Equal([lastMoment], june30.Items.Select(p => p.Id));
        Assert.Equal(2, fromJune30.TotalItems);
    }

    private static Payment NewPayment(
        Guid invoiceId,
        Guid createdBy,
        Guid? payerUserId = null,
        DateTimeOffset? paymentDate = null,
        string? payerNameOverride = null) =>
        Payment.ForInvoice(
            invoiceId,
            new PaymentDetails(500_000, PaymentMethod.Cash, paymentDate ?? DateTimeOffset.UtcNow.AddHours(-1), payerUserId,
                payerNameOverride, TransactionReference: null, Note: null),
            createdBy,
            DateTimeOffset.UtcNow);

    private async Task<Guid> InsertAsync(Payment payment)
    {
        await using var context = fixture.CreateContext();
        context.Payments.Add(payment);
        await context.SaveChangesAsync();
        return payment.Id;
    }

    // table is one of the fixed names above, never user input
    private async Task SoftDeleteAsync(string table, Guid id)
    {
        await using var context = fixture.CreateContext();
#pragma warning disable EF1002
        await context.Database.ExecuteSqlRawAsync(
            $"UPDATE {table} SET deleted_at = now(), deleted_by = {{0}} WHERE id = {{1}}", SentinelActors.System, id);
#pragma warning restore EF1002
    }

    private async Task<(Guid InvoiceId, Guid StaffId, Guid TenantId)> SeedInvoiceAsync()
    {
        await using var context = fixture.CreateContext();
        return await TestInvoices.SeedAsync(context);
    }
}
