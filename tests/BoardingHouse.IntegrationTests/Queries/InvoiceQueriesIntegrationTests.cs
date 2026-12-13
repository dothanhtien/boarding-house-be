using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.DTOs.Invoices;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Infrastructure.Queries;
using BoardingHouse.IntegrationTests.Fixtures;

namespace BoardingHouse.IntegrationTests.Queries;

public class InvoiceQueriesIntegrationTests(PostgresContainerFixture fixture)
    : IClassFixture<PostgresContainerFixture>, IAsyncLifetime
{
    public Task InitializeAsync() => fixture.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task GetAsync_ProjectsLeaseRoomPropertyAndAmounts_AndOrdersItemsBySortOrder()
    {
        var (invoiceId, _, _) = await SeedInvoiceAsync();
        await using (var context = fixture.CreateContext())
        {
            // Inserted out of order: the projection must not rely on insertion order
            context.InvoiceItems.AddRange(
                new InvoiceItem(invoiceId, InvoiceLine.Custom("Faucet repair", 1, 50_000), sortOrder: 1, DateTimeOffset.UtcNow),
                new InvoiceItem(invoiceId, InvoiceLine.Custom("Key copy", 2, 20_000), sortOrder: 0, DateTimeOffset.UtcNow));
            await context.Invoices.Where(i => i.Id == invoiceId).ExecuteUpdateAsync(u => u.SetProperty(i => i.PaidAmount, 500_000m));
            await context.SaveChangesAsync();
        }

        await using var readContext = fixture.CreateContext();
        var invoice = await new InvoiceQueries(readContext).GetAsync(invoiceId);

        Assert.NotNull(invoice);
        Assert.Equal("INV-2026-11-0001", invoice.InvoiceNumber);
        Assert.Equal("HD-001", invoice.LeaseCode);
        Assert.Equal("101", invoice.RoomNumber);
        Assert.Equal("Property", invoice.PropertyName);
        Assert.Equal(new DateOnly(2026, 11, 1), invoice.BillingMonth);
        Assert.Equal(500_000m, invoice.PaidAmount);
        Assert.Equal(1_500_000m, invoice.RemainingAmount);
        Assert.Equal(["Key copy", "Faucet repair"], invoice.Items.Select(i => i.Description));
        Assert.Equal(40_000m, invoice.Items[0].Amount);
        Assert.Empty(readContext.ChangeTracker.Entries());
    }

    [Fact]
    public async Task GetAsync_SoftDeletedLeaseRoomAndProperty_AreStillShown()
    {
        var (invoiceId, _, _) = await SeedInvoiceAsync();
        await using (var context = fixture.CreateContext())
        {
            var lease = await context.Leases.Include(l => l.Room).SingleAsync();
            await SoftDeleteAsync("leases", lease.Id);
            await SoftDeleteAsync("rooms", lease.RoomId);
            await SoftDeleteAsync("properties", lease.Room!.PropertyId);
        }

        await using var readContext = fixture.CreateContext();
        var invoice = await new InvoiceQueries(readContext).GetAsync(invoiceId);

        Assert.NotNull(invoice);
        Assert.Equal("HD-001", invoice.LeaseCode);
        Assert.Equal("101", invoice.RoomNumber);
        Assert.Equal("Property", invoice.PropertyName);
    }

    [Fact]
    public async Task GetAsync_SoftDeletedOrUnknownInvoice_ReturnsNull()
    {
        var (invoiceId, _, _) = await SeedInvoiceAsync();
        await SoftDeleteAsync("invoices", invoiceId);

        await using var context = fixture.CreateContext();
        var queries = new InvoiceQueries(context);

        Assert.Null(await queries.GetAsync(invoiceId));
        Assert.Null(await queries.GetAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task SearchAsync_AllowedOrganizations_ReturnsOnlyTheirLiveInvoices()
    {
        var (invoiceId, _, _) = await SeedInvoiceAsync();
        var (deletedInvoiceId, _, _) = await SeedInvoiceAsync();
        await SeedInvoiceAsync();
        await SoftDeleteAsync("invoices", deletedInvoiceId);
        await using var context = fixture.CreateContext();
        var organizationIds = await context.Invoices
            .IgnoreQueryFilters()
            .Where(i => i.Id == invoiceId || i.Id == deletedInvoiceId)
            .Select(i => i.OrganizationId)
            .ToListAsync();

        var result = await new InvoiceQueries(context).SearchAsync(
            new InvoiceListQuery(), organizationId: null, allowedOrganizationIds: organizationIds.ToHashSet());

        Assert.Equal([invoiceId], result.Items.Select(i => i.Id));
        Assert.Equal(1, result.TotalItems);
    }

    [Fact]
    public async Task GetGenerationRunAsync_MapsTheSkippedLeasesFromJson()
    {
        var (invoiceId, staffId, _) = await SeedInvoiceAsync();
        InvoiceGenerationRun run;
        await using (var context = fixture.CreateContext())
        {
            var invoice = await context.Invoices.SingleAsync(i => i.Id == invoiceId);
            var leaseId = invoice.LeaseId;
            run = InvoiceGenerationRun.Record(
                invoice.OrganizationId, propertyId: null, invoice.BillingMonth, staffId,
                DateTimeOffset.UtcNow.AddSeconds(-1), DateTimeOffset.UtcNow, createdCount: 2,
                [new InvoiceGenerationSkip(leaseId, "HD-001", "101", [new InvoiceGenerationSkipReason("missingReading", "No reading")])]);
            context.InvoiceGenerationRuns.Add(run);
            await context.SaveChangesAsync();
        }

        await using var readContext = fixture.CreateContext();
        var response = await new InvoiceQueries(readContext).GetGenerationRunAsync(run.Id);

        Assert.NotNull(response);
        Assert.Equal(new DateOnly(2026, 11, 1), response.BillingMonth);
        Assert.Equal(2, response.CreatedCount);
        Assert.Equal(1, response.SkippedCount);
        var skip = Assert.Single(response.Skipped);
        Assert.Equal("HD-001", skip.LeaseCode);
        Assert.Equal("missingReading", Assert.Single(skip.Reasons).Code);
        Assert.Null(await new InvoiceQueries(readContext).GetGenerationRunAsync(Guid.NewGuid()));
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
