using Microsoft.EntityFrameworkCore;
using Npgsql;
using BoardingHouse.Domain.Payments;
using BoardingHouse.Infrastructure.Repositories;
using BoardingHouse.IntegrationTests.Fixtures;

namespace BoardingHouse.IntegrationTests.Repositories;

public class PaymentRepositoryIntegrationTests(PostgresContainerFixture fixture)
    : IClassFixture<PostgresContainerFixture>, IAsyncLifetime
{
    public Task InitializeAsync() => fixture.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task AddAsync_OnlyStagesThePayment_UntilSaveChanges()
    {
        var (invoiceId, staffId, _) = await SeedInvoiceAsync();
        await using var context = fixture.CreateContext();
        var repository = new PaymentRepository(context);
        var payment = NewPayment(invoiceId, staffId);

        await repository.AddAsync(payment);

        Assert.Equal(EntityState.Added, context.Entry(payment).State);
        await using (var readContext = fixture.CreateContext())
        {
            Assert.False(await readContext.Payments.AnyAsync());
        }

        await context.SaveChangesAsync();

        await using var afterSave = fixture.CreateContext();
        var saved = await afterSave.Payments.SingleAsync();
        Assert.Equal(payment.Id, saved.Id);
        Assert.Equal(invoiceId, saved.InvoiceId);
        Assert.Equal(PaymentStatus.Pending, saved.Status);
    }

    [Fact]
    public async Task GetInvoiceIdAsync_ReturnsTheInvoiceOfThePayment()
    {
        var (invoiceId, staffId, _) = await SeedInvoiceAsync();
        var paymentId = await InsertAsync(NewPayment(invoiceId, staffId));

        await using var context = fixture.CreateContext();
        var repository = new PaymentRepository(context);

        Assert.Equal(invoiceId, await repository.GetInvoiceIdAsync(paymentId));
        Assert.Null(await repository.GetInvoiceIdAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task GetStatusAsync_ReturnsTheStatusOfThePayment()
    {
        var (invoiceId, staffId, _) = await SeedInvoiceAsync();
        var voided = NewPayment(invoiceId, staffId);
        voided.VoidByStaff("Typed the wrong amount", staffId, DateTimeOffset.UtcNow);
        var paymentId = await InsertAsync(voided);

        await using var context = fixture.CreateContext();
        var repository = new PaymentRepository(context);

        Assert.Equal(PaymentStatus.Voided, await repository.GetStatusAsync(paymentId));
        Assert.Null(await repository.GetStatusAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task GetForUpdateAsync_ReturnsATrackedPayment_AndLocksTheRowUntilCommit()
    {
        var (invoiceId, staffId, _) = await SeedInvoiceAsync();
        var paymentId = await InsertAsync(NewPayment(invoiceId, staffId));

        await using var context = fixture.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync();
        var payment = await new PaymentRepository(context).GetForUpdateAsync(paymentId);

        Assert.NotNull(payment);
        Assert.Equal(EntityState.Unchanged, context.Entry(payment).State);

        // Another connection cannot take the same row lock while the transaction is open
        await using (var other = fixture.CreateContext())
        {
            await using var otherTransaction = await other.Database.BeginTransactionAsync();
            var exception = await Assert.ThrowsAsync<PostgresException>(() => other.Database.ExecuteSqlRawAsync(
                "SELECT id FROM payments WHERE id = {0} FOR UPDATE NOWAIT", paymentId));
            Assert.Equal(PostgresErrorCodes.LockNotAvailable, exception.SqlState);
        }

        await transaction.CommitAsync();

        await using var afterCommit = fixture.CreateContext();
        await using var afterCommitTransaction = await afterCommit.Database.BeginTransactionAsync();
        await afterCommit.Database.ExecuteSqlRawAsync("SELECT id FROM payments WHERE id = {0} FOR UPDATE NOWAIT", paymentId);
    }

    [Fact]
    public async Task GetForUpdateAsync_UnknownPayment_ReturnsNull()
    {
        await SeedInvoiceAsync();

        await using var context = fixture.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync();

        Assert.Null(await new PaymentRepository(context).GetForUpdateAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task ListPendingForUpdateByInvoiceIdAsync_ReturnsOnlyThePendingPaymentsOfTheInvoice_TrackedAndOrderedById()
    {
        var (invoiceId, staffId, _) = await SeedInvoiceAsync();
        var (otherInvoiceId, otherStaffId, _) = await SeedInvoiceAsync();
        var firstPending = await InsertAsync(NewPayment(invoiceId, staffId));
        var secondPending = await InsertAsync(NewPayment(invoiceId, staffId));
        var confirmed = NewPayment(invoiceId, staffId);
        confirmed.ConfirmByStaff(staffId, DateTimeOffset.UtcNow);
        await InsertAsync(confirmed);
        var voided = NewPayment(invoiceId, staffId);
        voided.VoidByStaff("Typed the wrong amount", staffId, DateTimeOffset.UtcNow);
        await InsertAsync(voided);
        await InsertAsync(NewPayment(otherInvoiceId, otherStaffId));

        await using var context = fixture.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync();
        var payments = await new PaymentRepository(context).ListPendingForUpdateByInvoiceIdAsync(invoiceId);

        Assert.Equal(new[] { firstPending, secondPending }.Order(), payments.Select(p => p.Id));
        Assert.All(payments, p => Assert.Equal(EntityState.Unchanged, context.Entry(p).State));
    }

    [Fact]
    public async Task ListPendingForUpdateByInvoiceIdAsync_LocksTheRowsUntilCommit()
    {
        var (invoiceId, staffId, _) = await SeedInvoiceAsync();
        var paymentId = await InsertAsync(NewPayment(invoiceId, staffId));

        await using var context = fixture.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync();
        await new PaymentRepository(context).ListPendingForUpdateByInvoiceIdAsync(invoiceId);

        await using var other = fixture.CreateContext();
        await using var otherTransaction = await other.Database.BeginTransactionAsync();
        var exception = await Assert.ThrowsAsync<PostgresException>(() => other.Database.ExecuteSqlRawAsync(
            "SELECT id FROM payments WHERE id = {0} FOR UPDATE NOWAIT", paymentId));
        Assert.Equal(PostgresErrorCodes.LockNotAvailable, exception.SqlState);
    }

    [Fact]
    public async Task ListPendingForUpdateByInvoiceIdAsync_NoPendingPayments_ReturnsEmpty()
    {
        var (invoiceId, _, _) = await SeedInvoiceAsync();

        await using var context = fixture.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync();

        Assert.Empty(await new PaymentRepository(context).ListPendingForUpdateByInvoiceIdAsync(invoiceId));
    }

    private static Payment NewPayment(Guid invoiceId, Guid createdBy) =>
        Payment.ForInvoice(
            invoiceId,
            new PaymentDetails(500_000, PaymentMethod.Cash, DateTimeOffset.UtcNow.AddHours(-1), PayerUserId: null,
                PayerNameOverride: null, TransactionReference: null, Note: null),
            createdBy,
            DateTimeOffset.UtcNow);

    private async Task<Guid> InsertAsync(Payment payment)
    {
        await using var context = fixture.CreateContext();
        context.Payments.Add(payment);
        await context.SaveChangesAsync();
        return payment.Id;
    }

    private async Task<(Guid InvoiceId, Guid StaffId, Guid TenantId)> SeedInvoiceAsync()
    {
        await using var context = fixture.CreateContext();
        return await TestInvoices.SeedAsync(context);
    }
}
