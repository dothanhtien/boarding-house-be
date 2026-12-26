using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Invoices;
using BoardingHouse.Application.DTOs.Leases;
using BoardingHouse.Application.DTOs.Organizations;
using BoardingHouse.Application.DTOs.Payments;
using BoardingHouse.Application.Jobs;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Domain.Organizations;
using BoardingHouse.Domain.Payments;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.IntegrationTests.Fixtures;
using static BoardingHouse.IntegrationTests.Fixtures.TestJson;

namespace BoardingHouse.IntegrationTests.Controllers;

public class PaymentsControllerIntegrationTests(PostgresApiFactory factory)
    : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private readonly HttpClient _client = factory.CreateClient();

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);
    private static DateOnly CurrentMonth => BillingMonth.Of(Today).FirstDay;
    private static DateOnly PreviousMonth => CurrentMonth.AddMonths(-1);

    private Guid _actorId;
    private Guid _organizationId;
    private Guid _propertyId;
    private int _roomCount;

    public async Task InitializeAsync()
    {
        await factory.ResetAsync();
        _actorId = await factory.LoginAsPlatformAdminAsync(_client);
        _organizationId = await _client.CreateOrganizationAsync("Payment Org", _actorId);
        _propertyId = await _client.CreatePropertyAsync(_organizationId, "Payment Property");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    // Rent 3,000,000 for the current month, no deposit, no VAT: PENDING. A new room + active lease each time.
    // Created due today, then moved 30 days ahead so a run across UTC midnight cannot make the refresh mark it OVERDUE.
    private async Task<(InvoiceDetailResponse Invoice, Guid TenantId)> CreateInvoiceAsync(Guid? propertyId = null)
    {
        var roomId = await _client.CreateRoomAsync(propertyId ?? _propertyId, $"{101 + _roomCount++}");
        var (tenantId, _) = await factory.RegisterUserAsync("Payment Tenant");

        var leaseResponse = await _client.PostAsJsonAsync("/api/leases", new CreateLeaseRequest
        {
            RoomId = roomId,
            StartDate = PreviousMonth,
            MonthlyRent = 3_000_000,
            DepositAmount = 0,
            Tenants = [new CreateLeaseTenantRequest { UserId = tenantId, IsRepresentative = true }]
        }, JsonOptions);
        Assert.Equal(HttpStatusCode.Created, leaseResponse.StatusCode);
        var lease = await ReadDataAsync<LeaseResponse>(leaseResponse);

        var activateResponse = await _client.PostAsync($"/api/leases/{lease.Id}/activate", null);
        Assert.Equal(HttpStatusCode.OK, activateResponse.StatusCode);

        var invoiceResponse = await _client.PostAsJsonAsync(
            "/api/invoices", new CreateInvoiceRequest { LeaseId = lease.Id, BillingMonth = CurrentMonth }, JsonOptions);
        Assert.Equal(HttpStatusCode.Created, invoiceResponse.StatusCode);
        var invoice = await ReadDataAsync<InvoiceDetailResponse>(invoiceResponse);
        Assert.Equal(3_000_000, invoice.TotalAmount);

        var dueDate = Today.AddDays(30);
        await SetDueDateAsync(invoice.Id, dueDate);

        return (invoice with { DueDate = dueDate }, tenantId);
    }

    // Admin of a brand-new organization: holds every payment permission, but not in _organizationId
    private static RecordPaymentRequest Cash(decimal amount, bool confirm = false) => new()
    {
        Amount = amount,
        Method = PaymentMethod.Cash,
        PaymentDate = DateTimeOffset.UtcNow.AddMinutes(-1),
        Confirm = confirm
    };

    private Task<HttpResponseMessage> RecordAsync(Guid invoiceId, RecordPaymentRequest request, HttpClient? client = null) =>
        (client ?? _client).PostAsJsonAsync($"/api/invoices/{invoiceId}/payments", request, JsonOptions);

    private async Task<PaymentResponse> RecordOkAsync(Guid invoiceId, RecordPaymentRequest request, HttpClient? client = null)
    {
        var response = await RecordAsync(invoiceId, request, client);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await ReadDataAsync<PaymentResponse>(response);
    }

    private Task<HttpResponseMessage> GetPaymentAsync(Guid id, HttpClient? client = null) =>
        (client ?? _client).GetAsync($"/api/payments/{id}");

    private async Task<PaymentResponse> GetPaymentOkAsync(Guid id)
    {
        var response = await GetPaymentAsync(id);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadDataAsync<PaymentResponse>(response);
    }

    private async Task<InvoiceDetailResponse> GetInvoiceOkAsync(Guid id)
    {
        var response = await _client.GetAsync($"/api/invoices/{id}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadDataAsync<InvoiceDetailResponse>(response);
    }

    private async Task<List<InvoiceStatusHistory>> GetStatusHistoriesAsync(Guid invoiceId)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().InvoiceStatusHistories
            .AsNoTracking()
            .Where(h => h.InvoiceId == invoiceId)
            .OrderBy(h => h.ChangedAt)
            .ThenBy(h => h.Id)
            .ToListAsync();
    }

    private Task<HttpResponseMessage> ConfirmAsync(Guid id, HttpClient? client = null) =>
        (client ?? _client).PostAsync($"/api/payments/{id}/confirm", null);

    private async Task<PaymentResponse> ConfirmOkAsync(Guid id)
    {
        var response = await ConfirmAsync(id);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadDataAsync<PaymentResponse>(response);
    }

    private Task<HttpResponseMessage> VoidAsync(Guid id, string reason = "Bounced transfer", HttpClient? client = null) =>
        (client ?? _client).PostAsJsonAsync($"/api/payments/{id}/void", new VoidPaymentRequest { Reason = reason }, JsonOptions);

    private async Task<PaymentResponse> VoidOkAsync(Guid id, string reason = "Bounced transfer")
    {
        var response = await VoidAsync(id, reason);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadDataAsync<PaymentResponse>(response);
    }

    private async Task SetDueDateAsync(Guid invoiceId, DateOnly dueDate)
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var invoice = await context.Invoices.SingleAsync(i => i.Id == invoiceId);
        TestEntities.Set(invoice, new { DueDate = dueDate });
        await context.SaveChangesAsync();
    }

    private Task<HttpResponseMessage> CancelInvoiceAsync(Guid invoiceId) =>
        _client.PostAsJsonAsync(
            $"/api/invoices/{invoiceId}/cancel", new CancelInvoiceRequest { Reason = "Wrong meter reading" }, JsonOptions);

    private Task<HttpResponseMessage> GetByInvoiceAsync(Guid invoiceId, HttpClient? client = null) =>
        (client ?? _client).GetAsync($"/api/invoices/{invoiceId}/payments");

    private async Task<List<PaymentResponse>> GetByInvoiceOkAsync(Guid invoiceId)
    {
        var response = await GetByInvoiceAsync(invoiceId);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadDataAsync<List<PaymentResponse>>(response);
    }

    // Noon UTC, daysAgo days before today: far from midnight, so the From/To filters are deterministic
    private static DateTimeOffset NoonUtc(int daysAgo) => NoonUtc(Today.AddDays(-daysAgo));

    private static DateTimeOffset NoonUtc(DateOnly date) => new(date.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero);

    private Task<HttpResponseMessage> ListAsync(string queryString = "", HttpClient? client = null) =>
        (client ?? _client).GetAsync($"/api/payments{queryString}");

    private async Task<PagedResult<PaymentResponse>> ListOkAsync(string queryString = "", HttpClient? client = null)
    {
        var response = await ListAsync(queryString, client);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadDataAsync<PagedResult<PaymentResponse>>(response);
    }

    [Fact]
    public async Task Record_WithoutConfirm_CreatesAPendingPaymentAndLeavesTheInvoiceUnpaid()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        var paidAt = DateTimeOffset.UtcNow.AddHours(-2);

        var response = await RecordAsync(invoice.Id, Cash(1_000_000) with
        {
            PaymentDate = paidAt,
            TransactionReference = " RCPT-0001 ",
            Note = "Paid at the office"
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var payment = await ReadDataAsync<PaymentResponse>(response);
        Assert.Equal($"/api/payments/{payment.Id}", response.Headers.Location!.AbsolutePath);
        Assert.Equal(PaymentStatus.Pending, payment.Status);
        Assert.Equal(1_000_000, payment.Amount);
        Assert.Equal(PaymentMethod.Cash, payment.Method);
        Assert.Equal(paidAt.ToUnixTimeMilliseconds(), payment.PaymentDate.ToUnixTimeMilliseconds());
        Assert.Equal("RCPT-0001", payment.TransactionReference);
        Assert.Equal("Paid at the office", payment.Note);
        Assert.Equal(invoice.Id, payment.InvoiceId);
        Assert.Equal(invoice.InvoiceNumber, payment.InvoiceNumber);
        Assert.Equal(invoice.LeaseCode, payment.LeaseCode);
        Assert.Equal(invoice.RoomNumber, payment.RoomNumber);
        Assert.Equal("Payment Property", payment.PropertyName);
        Assert.Equal(_organizationId, payment.OrganizationId);
        Assert.Equal(_actorId, payment.CreatedBy);
        Assert.Null(payment.ConfirmedAt);

        var after = await GetInvoiceOkAsync(invoice.Id);
        Assert.Equal(0, after.PaidAmount);
        Assert.Equal(InvoiceStatus.Pending, after.Status);
    }

    [Fact]
    public async Task Record_WithConfirm_MarksTheInvoicePartialAndRecordsTheChange()
    {
        var (invoice, _) = await CreateInvoiceAsync();

        var payment = await RecordOkAsync(invoice.Id, Cash(1_000_000, confirm: true));

        Assert.Equal(PaymentStatus.Confirmed, payment.Status);
        Assert.Equal(_actorId, payment.ConfirmedBy);
        Assert.NotNull(payment.ConfirmedAt);

        var after = await GetInvoiceOkAsync(invoice.Id);
        Assert.Equal(1_000_000, after.PaidAmount);
        Assert.Equal(2_000_000, after.RemainingAmount);
        Assert.Equal(InvoiceStatus.Partial, after.Status);

        var history = (await GetStatusHistoriesAsync(invoice.Id)).Last();
        Assert.Equal(InvoiceStatus.Pending, history.OldStatus);
        Assert.Equal(InvoiceStatus.Partial, history.NewStatus);
        Assert.Equal(_actorId, history.ChangedBy);
    }

    [Fact]
    public async Task Record_TheWholeAmountWithConfirm_MarksTheInvoicePaid()
    {
        var (invoice, _) = await CreateInvoiceAsync();

        await RecordOkAsync(invoice.Id, Cash(3_000_000, confirm: true));

        var after = await GetInvoiceOkAsync(invoice.Id);
        Assert.Equal(3_000_000, after.PaidAmount);
        Assert.Equal(0, after.RemainingAmount);
        Assert.Equal(InvoiceStatus.Paid, after.Status);
    }

    [Fact]
    public async Task Record_MoreThanTheRemainingAmount_ReturnsBadRequest()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        await RecordOkAsync(invoice.Id, Cash(1_000_000, confirm: true));

        var response = await RecordAsync(invoice.Id, Cash(2_000_001));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Amount must not exceed the remaining amount of the invoice (2000000)", await ReadTitleAsync(response));
    }

    [Fact]
    public async Task Record_PendingPaymentsDoNotCountTowardsTheRemainingAmount()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        await RecordOkAsync(invoice.Id, Cash(3_000_000));

        var response = await RecordAsync(invoice.Id, Cash(3_000_000));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Record_ForACancelledInvoice_ReturnsConflict()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        Assert.Equal(HttpStatusCode.OK, (await CancelInvoiceAsync(invoice.Id)).StatusCode);

        var response = await RecordAsync(invoice.Id, Cash(1_000_000));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("A cancelled invoice cannot take payments", await ReadTitleAsync(response));
    }

    [Fact]
    public async Task Record_WithoutPayer_DefaultsToTheRepresentativeTenant()
    {
        var (invoice, tenantId) = await CreateInvoiceAsync();

        var payment = await RecordOkAsync(invoice.Id, Cash(1_000_000));

        Assert.Equal(tenantId, payment.PayerUserId);
        Assert.Null(payment.PayerNameOverride);
        Assert.Equal("Payment Tenant", payment.PayerName);
    }

    [Fact]
    public async Task Record_PayerName_KeepsItWithoutAPayerUser()
    {
        var (invoice, _) = await CreateInvoiceAsync();

        var payment = await RecordOkAsync(invoice.Id, Cash(1_000_000) with { PayerNameOverride = "Tenant's mother" });

        Assert.Null(payment.PayerUserId);
        Assert.Equal("Tenant's mother", payment.PayerNameOverride);
        Assert.Equal("Tenant's mother", payment.PayerName);
    }

    [Fact]
    public async Task Record_PayerWhoIsNotATenantOfTheLease_ReturnsBadRequest()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        var (strangerId, _) = await factory.RegisterUserAsync("Stranger");

        var response = await RecordAsync(invoice.Id, Cash(1_000_000) with { PayerUserId = strangerId });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = await ReadErrorsAsync(response);
        Assert.Equal("PayerUserId must be a tenant of the lease", errors.GetProperty("payerUserId")[0].GetString());
    }

    [Fact]
    public async Task Record_GatewayMethod_ReturnsBadRequest()
    {
        var (invoice, _) = await CreateInvoiceAsync();

        var response = await RecordAsync(invoice.Id, Cash(1_000_000) with { Method = PaymentMethod.VnPay });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Record_UnknownInvoice_ReturnsNotFound()
    {
        var id = Guid.NewGuid();

        var response = await RecordAsync(id, Cash(1_000_000));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(NotFoundMessages.Invoice(id), await ReadTitleAsync(response));
    }

    [Fact]
    public async Task Record_InvoiceOfAnotherOrganization_ReturnsNotFound()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        var (otherClient, _) = await factory.CreateOtherOrganizationMemberClientAsync();

        var response = await RecordAsync(invoice.Id, Cash(1_000_000), otherClient);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(await GetByInvoiceOkAsync(invoice.Id));
    }

    [Fact]
    public async Task Record_PlatformStaff_ReturnsForbidden()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        var staffClient = await factory.CreatePlatformStaffClientAsync();

        var response = await RecordAsync(invoice.Id, Cash(1_000_000), staffClient);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // payment:confirm is organization-scoped: platform staff only hold payment:read
    [Fact]
    public async Task Confirm_PlatformStaff_ReturnsForbiddenAndLeavesItPending()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        var payment = await RecordOkAsync(invoice.Id, Cash(1_000_000));
        var staffClient = await factory.CreatePlatformStaffClientAsync();

        var response = await ConfirmAsync(payment.Id, staffClient);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(PaymentStatus.Pending, (await GetPaymentOkAsync(payment.Id)).Status);
        Assert.Equal(0, (await GetInvoiceOkAsync(invoice.Id)).PaidAmount);
    }

    [Fact]
    public async Task Record_OrganizationStaffWithConfirm_ConfirmsThePayment()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        var staffClient = await factory.CreateOrganizationMemberClientAsync(_organizationId);

        var payment = await RecordOkAsync(invoice.Id, Cash(1_000_000, confirm: true), staffClient);

        Assert.Equal(PaymentStatus.Confirmed, payment.Status);
    }

    [Fact]
    public async Task GetById_ReturnsThePayment()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        var recorded = await RecordOkAsync(invoice.Id, Cash(1_000_000));

        var payment = await GetPaymentOkAsync(recorded.Id);

        Assert.Equal(recorded, payment);
    }

    [Fact]
    public async Task GetById_UnknownPayment_ReturnsNotFound()
    {
        var id = Guid.NewGuid();

        var response = await GetPaymentAsync(id);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(NotFoundMessages.Payment(id), await ReadTitleAsync(response));
    }

    [Fact]
    public async Task GetById_PaymentOfAnotherOrganization_ReturnsNotFound()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        var payment = await RecordOkAsync(invoice.Id, Cash(1_000_000));
        var (otherClient, _) = await factory.CreateOtherOrganizationMemberClientAsync();

        var response = await GetPaymentAsync(payment.Id, otherClient);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetById_PlatformStaff_ReturnsThePayment()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        var payment = await RecordOkAsync(invoice.Id, Cash(1_000_000));
        var staffClient = await factory.CreatePlatformStaffClientAsync();

        var response = await GetPaymentAsync(payment.Id, staffClient);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Confirm_TwoPayments_MarkTheInvoicePartialThenPaidWithHistory()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        var first = await RecordOkAsync(invoice.Id, Cash(1_000_000));
        var second = await RecordOkAsync(invoice.Id, Cash(2_000_000));

        var confirmed = await ConfirmOkAsync(first.Id);

        Assert.Equal(PaymentStatus.Confirmed, confirmed.Status);
        Assert.Equal(_actorId, confirmed.ConfirmedBy);
        Assert.NotNull(confirmed.ConfirmedAt);
        Assert.Equal(InvoiceStatus.Partial, (await GetInvoiceOkAsync(invoice.Id)).Status);

        await ConfirmOkAsync(second.Id);

        var after = await GetInvoiceOkAsync(invoice.Id);
        Assert.Equal(3_000_000, after.PaidAmount);
        Assert.Equal(InvoiceStatus.Paid, after.Status);
        var histories = await GetStatusHistoriesAsync(invoice.Id);
        Assert.Equal(
            [InvoiceStatus.Pending, InvoiceStatus.Partial, InvoiceStatus.Paid],
            histories.Select(h => h.NewStatus));
        Assert.All(histories.Skip(1), h => Assert.Equal(_actorId, h.ChangedBy));
    }

    [Fact]
    public async Task Confirm_ExceedingTheRemainingAmount_ReturnsBadRequestAndLeavesItPending()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        var first = await RecordOkAsync(invoice.Id, Cash(2_000_000));
        var second = await RecordOkAsync(invoice.Id, Cash(2_000_000));
        await ConfirmOkAsync(first.Id);

        var response = await ConfirmAsync(second.Id);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Amount must not exceed the remaining amount of the invoice (1000000)", await ReadTitleAsync(response));
        Assert.Equal(PaymentStatus.Pending, (await GetPaymentOkAsync(second.Id)).Status);
        Assert.Equal(2_000_000, (await GetInvoiceOkAsync(invoice.Id)).PaidAmount);
    }

    [Fact]
    public async Task Confirm_TwoPaymentsAtOnceThatTogetherExceedTheInvoice_OnlyOneSucceeds()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        var first = await RecordOkAsync(invoice.Id, Cash(2_000_000));
        var second = await RecordOkAsync(invoice.Id, Cash(2_000_000));

        var responses = await Task.WhenAll(ConfirmAsync(first.Id), ConfirmAsync(second.Id));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.BadRequest);
        var after = await GetInvoiceOkAsync(invoice.Id);
        Assert.Equal(2_000_000, after.PaidAmount);
        Assert.Equal(InvoiceStatus.Partial, after.Status);
    }

    [Fact]
    public async Task Confirm_AlreadyConfirmed_ReturnsConflict()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        var payment = await RecordOkAsync(invoice.Id, Cash(1_000_000, confirm: true));

        var response = await ConfirmAsync(payment.Id);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("Only pending payments can be confirmed", await ReadTitleAsync(response));
        Assert.Equal(1_000_000, (await GetInvoiceOkAsync(invoice.Id)).PaidAmount);
    }

    // A pending payment as a tenant's online checkout leaves it
    private async Task<Guid> RecordPendingVnPayAsync(Guid invoiceId)
    {
        var payment = await RecordOkAsync(invoiceId, Cash(1_000_000));
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var entity = await context.Payments.SingleAsync(p => p.Id == payment.Id);
        TestEntities.Set(entity, new { Method = PaymentMethod.VnPay });
        await context.SaveChangesAsync();
        return payment.Id;
    }

    [Fact]
    public async Task Confirm_PendingOnlinePayment_ReturnsConflictAndLeavesItPending()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        var paymentId = await RecordPendingVnPayAsync(invoice.Id);

        var response = await ConfirmAsync(paymentId);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(Payment.GatewayConfirmOnlyMessage, await ReadTitleAsync(response));
        Assert.Equal(PaymentStatus.Pending, (await GetPaymentOkAsync(paymentId)).Status);
        Assert.Equal(0, (await GetInvoiceOkAsync(invoice.Id)).PaidAmount);
    }

    [Fact]
    public async Task Void_PendingOnlinePayment_ReturnsConflictAndLeavesItPending()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        var paymentId = await RecordPendingVnPayAsync(invoice.Id);

        var response = await VoidAsync(paymentId);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(Payment.GatewayPendingVoidMessage, await ReadTitleAsync(response));
        Assert.Equal(PaymentStatus.Pending, (await GetPaymentOkAsync(paymentId)).Status);
    }

    [Fact]
    public async Task Confirm_UnknownPayment_ReturnsNotFound()
    {
        var id = Guid.NewGuid();

        var response = await ConfirmAsync(id);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(NotFoundMessages.Payment(id), await ReadTitleAsync(response));
    }

    [Fact]
    public async Task Confirm_PaymentOfAnotherOrganization_ReturnsNotFound()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        var payment = await RecordOkAsync(invoice.Id, Cash(1_000_000));
        var (otherClient, _) = await factory.CreateOtherOrganizationMemberClientAsync();

        var response = await ConfirmAsync(payment.Id, otherClient);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(PaymentStatus.Pending, (await GetPaymentOkAsync(payment.Id)).Status);
    }

    [Fact]
    public async Task Confirm_OrganizationStaff_ReturnsOk()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        var payment = await RecordOkAsync(invoice.Id, Cash(1_000_000));
        var staffClient = await factory.CreateOrganizationMemberClientAsync(_organizationId);

        var response = await ConfirmAsync(payment.Id, staffClient);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Void_ConfirmedPayment_TakesItOffTheInvoiceAndRecordsTheReason()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        var payment = await RecordOkAsync(invoice.Id, Cash(1_000_000, confirm: true));

        var voided = await VoidOkAsync(payment.Id, "  Bounced transfer  ");

        Assert.Equal(PaymentStatus.Voided, voided.Status);
        Assert.Equal("Bounced transfer", voided.VoidReason);
        Assert.Equal(_actorId, voided.VoidedBy);
        Assert.NotNull(voided.VoidedAt);
        Assert.NotNull(voided.ConfirmedAt);

        var after = await GetInvoiceOkAsync(invoice.Id);
        Assert.Equal(0, after.PaidAmount);
        Assert.Equal(InvoiceStatus.Pending, after.Status);
        var history = (await GetStatusHistoriesAsync(invoice.Id)).Last();
        Assert.Equal(InvoiceStatus.Partial, history.OldStatus);
        Assert.Equal(InvoiceStatus.Pending, history.NewStatus);
        Assert.Equal(_actorId, history.ChangedBy);
    }

    [Fact]
    public async Task Void_PaymentOfAPaidInvoicePastItsDueDate_MakesItOverdue()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        var payment = await RecordOkAsync(invoice.Id, Cash(3_000_000, confirm: true));
        await SetDueDateAsync(invoice.Id, Today.AddDays(-1));

        await VoidOkAsync(payment.Id);

        var after = await GetInvoiceOkAsync(invoice.Id);
        Assert.Equal(0, after.PaidAmount);
        Assert.Equal(InvoiceStatus.Overdue, after.Status);
    }

    [Fact]
    public async Task Confirm_PaidOnTheDueDateAfterTheLateFeeWasCharged_SettlesTheInvoiceWithoutTheFee()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        await SetLateFeeAsync(10);
        var dueDate = Today.AddDays(-2);
        var paidAt = new DateTimeOffset(dueDate.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero);
        var payment = await RecordOkAsync(invoice.Id, Cash(3_000_000) with { PaymentDate = paidAt });
        await SetDueDateAsync(invoice.Id, dueDate);
        using (var scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<MarkOverdueInvoicesJob>().RunAsync();
        }
        Assert.Equal(300_000, (await GetInvoiceOkAsync(invoice.Id)).LateFeeAmount);

        var response = await _client.PostAsync($"/api/payments/{payment.Id}/confirm", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var after = await GetInvoiceOkAsync(invoice.Id);
        Assert.Equal((InvoiceStatus.Paid, 0m, 3_000_000m), (after.Status, after.LateFeeAmount, after.TotalAmount));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConfirmAndVoid_OnTimeAndLatePayments_KeepTheFeeOnWhatWasUnpaidAfterTheDueDate(bool lateFirst)
    {
        var (invoice, _) = await CreateInvoiceAsync();
        await SetLateFeeAsync(10);
        var dueDate = Today.AddDays(-2);
        // The last moment of the due date still counts as on time
        var paidAt = new DateTimeOffset(dueDate.ToDateTime(new TimeOnly(23, 59, 59)), TimeSpan.Zero);
        var onTime = await RecordOkAsync(invoice.Id, Cash(1_000_000) with { PaymentDate = paidAt });
        var late = await RecordOkAsync(invoice.Id, Cash(1_500_000));
        await SetDueDateAsync(invoice.Id, dueDate);

        await ConfirmOkAsync(lateFirst ? late.Id : onTime.Id);
        await ConfirmOkAsync(lateFirst ? onTime.Id : late.Id);
        Assert.Equal(200_000, (await GetInvoiceOkAsync(invoice.Id)).LateFeeAmount);

        await VoidOkAsync(onTime.Id);
        var after = await GetInvoiceOkAsync(invoice.Id);
        Assert.Equal((InvoiceStatus.Overdue, 300_000m, 1_500_000m), (after.Status, after.LateFeeAmount, after.PaidAmount));
    }

    private async Task SetLateFeeAsync(decimal percent)
    {
        var response = await _client.PatchAsJsonAsync(
            $"/api/organizations/{_organizationId}/settings",
            new UpdateOrganizationSettingsRequest { LateFeeType = LateFeeType.Percent, LateFeeValue = percent },
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Void_PendingPayment_LeavesTheInvoice()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        await RecordOkAsync(invoice.Id, Cash(1_000_000, confirm: true));
        var pending = await RecordOkAsync(invoice.Id, Cash(500_000));

        var voided = await VoidOkAsync(pending.Id, "Typed the wrong amount");

        Assert.Equal(PaymentStatus.Voided, voided.Status);
        Assert.Null(voided.ConfirmedAt);
        var after = await GetInvoiceOkAsync(invoice.Id);
        Assert.Equal(1_000_000, after.PaidAmount);
        Assert.Equal(InvoiceStatus.Partial, after.Status);
    }

    [Fact]
    public async Task Void_Twice_ReturnsConflict()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        var payment = await RecordOkAsync(invoice.Id, Cash(1_000_000, confirm: true));
        await VoidOkAsync(payment.Id);

        var response = await VoidAsync(payment.Id);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("The payment is already voided", await ReadTitleAsync(response));
        Assert.Equal(0, (await GetInvoiceOkAsync(invoice.Id)).PaidAmount);
    }

    [Fact]
    public async Task Void_ThenConfirm_ReturnsConflict()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        var payment = await RecordOkAsync(invoice.Id, Cash(1_000_000));
        await VoidOkAsync(payment.Id);

        var response = await ConfirmAsync(payment.Id);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Void_BlankReason_ReturnsBadRequest()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        var payment = await RecordOkAsync(invoice.Id, Cash(1_000_000));

        var response = await VoidAsync(payment.Id, "   ");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(PaymentStatus.Pending, (await GetPaymentOkAsync(payment.Id)).Status);
    }

    [Fact]
    public async Task Void_OrganizationStaff_ReturnsForbidden()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        var payment = await RecordOkAsync(invoice.Id, Cash(1_000_000, confirm: true));
        var staffClient = await factory.CreateOrganizationMemberClientAsync(_organizationId);

        var response = await VoidAsync(payment.Id, client: staffClient);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(PaymentStatus.Confirmed, (await GetPaymentOkAsync(payment.Id)).Status);
    }

    [Fact]
    public async Task Void_OrganizationAdmin_ReturnsOk()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        var payment = await RecordOkAsync(invoice.Id, Cash(1_000_000, confirm: true));
        var adminClient = await factory.CreateOrganizationMemberClientAsync(_organizationId, RoleSlugs.OrganizationAdmin);

        var response = await VoidAsync(payment.Id, client: adminClient);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Void_PaymentOfAnotherOrganization_ReturnsNotFound()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        var payment = await RecordOkAsync(invoice.Id, Cash(1_000_000, confirm: true));
        var (otherClient, _) = await factory.CreateOtherOrganizationMemberClientAsync();

        var response = await VoidAsync(payment.Id, client: otherClient);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(PaymentStatus.Confirmed, (await GetPaymentOkAsync(payment.Id)).Status);
    }

    // A wrong payment is voided and recorded again: the voided amount is free for the new one
    [Fact]
    public async Task Void_ConfirmedPayment_ThenRecordingTheWholeAmountAgain_IsAccepted()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        var wrong = await RecordOkAsync(invoice.Id, Cash(3_000_000, confirm: true));
        await VoidOkAsync(wrong.Id, "Recorded on the wrong invoice");

        var again = await RecordOkAsync(invoice.Id, Cash(3_000_000, confirm: true));

        Assert.Equal(PaymentStatus.Confirmed, again.Status);
        var after = await GetInvoiceOkAsync(invoice.Id);
        Assert.Equal(3_000_000, after.PaidAmount);
        Assert.Equal(InvoiceStatus.Paid, after.Status);
    }

    [Fact]
    public async Task Void_UnknownPayment_ReturnsNotFound()
    {
        var id = Guid.NewGuid();

        var response = await VoidAsync(id);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(NotFoundMessages.Payment(id), await ReadTitleAsync(response));
    }

    [Fact]
    public async Task Void_PlatformStaff_ReturnsForbiddenAndLeavesItConfirmed()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        var payment = await RecordOkAsync(invoice.Id, Cash(1_000_000, confirm: true));
        var staffClient = await factory.CreatePlatformStaffClientAsync();

        var response = await VoidAsync(payment.Id, client: staffClient);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(PaymentStatus.Confirmed, (await GetPaymentOkAsync(payment.Id)).Status);
        Assert.Equal(1_000_000, (await GetInvoiceOkAsync(invoice.Id)).PaidAmount);
    }

    [Fact]
    public async Task CancelInvoice_WithPendingPayments_VoidsThem()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        var first = await RecordOkAsync(invoice.Id, Cash(1_000_000));
        var second = await RecordOkAsync(invoice.Id, Cash(2_000_000));
        var (otherInvoice, _) = await CreateInvoiceAsync();
        var untouched = await RecordOkAsync(otherInvoice.Id, Cash(1_000_000));

        var response = await CancelInvoiceAsync(invoice.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        foreach (var id in new[] { first.Id, second.Id })
        {
            var payment = await GetPaymentOkAsync(id);
            Assert.Equal(PaymentStatus.Voided, payment.Status);
            Assert.Equal(Payment.InvoiceCancelledReason, payment.VoidReason);
            Assert.Equal(_actorId, payment.VoidedBy);
        }
        Assert.Equal(PaymentStatus.Pending, (await GetPaymentOkAsync(untouched.Id)).Status);
    }

    [Fact]
    public async Task CancelInvoice_WithAConfirmedPayment_ReturnsConflictAndKeepsThePendingOnes()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        await RecordOkAsync(invoice.Id, Cash(1_000_000, confirm: true));
        var pending = await RecordOkAsync(invoice.Id, Cash(500_000));

        var response = await CancelInvoiceAsync(invoice.Id);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(PaymentStatus.Pending, (await GetPaymentOkAsync(pending.Id)).Status);
    }

    [Fact]
    public async Task CancelInvoice_AfterVoidingTheConfirmedPayment_Succeeds()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        var payment = await RecordOkAsync(invoice.Id, Cash(1_000_000, confirm: true));
        await VoidOkAsync(payment.Id);

        var response = await CancelInvoiceAsync(invoice.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(InvoiceStatus.Cancelled, (await GetInvoiceOkAsync(invoice.Id)).Status);
    }

    [Fact]
    public async Task GetByInvoice_ReturnsEveryPaymentOfTheInvoiceByPaymentDate()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        var later = await RecordOkAsync(invoice.Id, Cash(500_000) with { PaymentDate = DateTimeOffset.UtcNow.AddDays(-1) });
        var earlier = await RecordOkAsync(invoice.Id, Cash(1_000_000, confirm: true) with { PaymentDate = DateTimeOffset.UtcNow.AddDays(-3) });
        await VoidOkAsync(later.Id, "Typed the wrong amount");
        var (otherInvoice, _) = await CreateInvoiceAsync();
        await RecordOkAsync(otherInvoice.Id, Cash(1_000));

        var payments = await GetByInvoiceOkAsync(invoice.Id);

        Assert.Equal([earlier.Id, later.Id], payments.Select(p => p.Id));
        Assert.Equal([PaymentStatus.Confirmed, PaymentStatus.Voided], payments.Select(p => p.Status));
    }

    [Fact]
    public async Task GetByInvoice_InvoiceWithoutPayments_ReturnsEmpty()
    {
        var (invoice, _) = await CreateInvoiceAsync();

        Assert.Empty(await GetByInvoiceOkAsync(invoice.Id));
    }

    [Fact]
    public async Task GetByInvoice_UnknownInvoice_ReturnsNotFound()
    {
        var id = Guid.NewGuid();

        var response = await GetByInvoiceAsync(id);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(NotFoundMessages.Invoice(id), await ReadTitleAsync(response));
    }

    [Fact]
    public async Task GetByInvoice_InvoiceOfAnotherOrganization_ReturnsNotFound()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        await RecordOkAsync(invoice.Id, Cash(1_000_000));
        var (otherClient, _) = await factory.CreateOtherOrganizationMemberClientAsync();

        var response = await GetByInvoiceAsync(invoice.Id, otherClient);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetByInvoice_PlatformStaff_ReturnsThePayments()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        var payment = await RecordOkAsync(invoice.Id, Cash(1_000_000));
        var staffClient = await factory.CreatePlatformStaffClientAsync();

        var response = await GetByInvoiceAsync(invoice.Id, staffClient);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal([payment.Id], (await ReadDataAsync<List<PaymentResponse>>(response)).Select(p => p.Id));
    }

    [Fact]
    public async Task GetByInvoice_CancelledInvoice_ShowsThePaymentsItVoided()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        var payment = await RecordOkAsync(invoice.Id, Cash(1_000_000));
        Assert.Equal(HttpStatusCode.OK, (await CancelInvoiceAsync(invoice.Id)).StatusCode);

        var voided = Assert.Single(await GetByInvoiceOkAsync(invoice.Id));

        Assert.Equal(payment.Id, voided.Id);
        Assert.Equal(PaymentStatus.Voided, voided.Status);
        Assert.Equal(Payment.InvoiceCancelledReason, voided.VoidReason);
    }

    [Fact]
    public async Task GetAll_DefaultsToTheLatestPaymentFirst()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        var older = await RecordOkAsync(invoice.Id, Cash(500_000) with { PaymentDate = NoonUtc(5) });
        var newer = await RecordOkAsync(invoice.Id, Cash(700_000) with { PaymentDate = NoonUtc(1) });

        var result = await ListOkAsync();

        Assert.Equal([newer.Id, older.Id], result.Items.Select(p => p.Id));
        Assert.Equal(2, result.TotalItems);
    }

    [Fact]
    public async Task GetAll_FiltersByStatusMethodAndDates()
    {
        // One "today" for the payment dates and the filter bounds: a run across UTC midnight cannot shift one but not
        // the other
        var today = Today;
        var (invoice, _) = await CreateInvoiceAsync();
        var cash = await RecordOkAsync(invoice.Id, Cash(500_000, confirm: true) with { PaymentDate = NoonUtc(today.AddDays(-10)) });
        var transfer = await RecordOkAsync(
            invoice.Id, Cash(700_000) with { Method = PaymentMethod.BankTransfer, PaymentDate = NoonUtc(today.AddDays(-2)) });

        Assert.Equal([transfer.Id], (await ListOkAsync("?status=pending")).Items.Select(p => p.Id));
        Assert.Equal([cash.Id], (await ListOkAsync("?method=cash")).Items.Select(p => p.Id));
        Assert.Equal(
            [transfer.Id],
            (await ListOkAsync($"?from={today.AddDays(-2):yyyy-MM-dd}&to={today:yyyy-MM-dd}")).Items.Select(p => p.Id));
        Assert.Equal(
            [cash.Id],
            (await ListOkAsync($"?to={today.AddDays(-10):yyyy-MM-dd}")).Items.Select(p => p.Id));
    }

    [Fact]
    public async Task GetAll_FiltersByPropertyAndSearch()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        var secondPropertyId = await _client.CreatePropertyAsync(_organizationId, "Second Payment Property");
        var (secondInvoice, _) = await CreateInvoiceAsync(secondPropertyId);
        var first = await RecordOkAsync(invoice.Id, Cash(500_000) with { TransactionReference = "FT-ALPHA-01" });
        var second = await RecordOkAsync(secondInvoice.Id, Cash(700_000));

        Assert.Equal([second.Id], (await ListOkAsync($"?propertyId={secondPropertyId}")).Items.Select(p => p.Id));
        Assert.Equal([first.Id], (await ListOkAsync("?search=alpha")).Items.Select(p => p.Id));
        Assert.Equal(
            [second.Id],
            (await ListOkAsync($"?search={secondInvoice.LeaseCode}")).Items.Select(p => p.Id));
    }

    [Fact]
    public async Task GetAll_OrganizationMember_SeesOnlyTheirOrganization()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        var own = await RecordOkAsync(invoice.Id, Cash(1_000));
        var otherOrganizationId = await _client.CreateOrganizationAsync("Other Payment Org", _actorId);
        var otherPropertyId = await _client.CreatePropertyAsync(otherOrganizationId, "Other Payment Property");
        var (otherInvoice, _) = await CreateInvoiceAsync(otherPropertyId);
        await RecordOkAsync(otherInvoice.Id, Cash(2_000));
        var memberClient = await factory.CreateOrganizationMemberClientAsync(_organizationId);

        var result = await ListOkAsync(client: memberClient);

        Assert.Equal([own.Id], result.Items.Select(p => p.Id));
        var response = await ListAsync($"?organizationId={otherOrganizationId}", memberClient);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetAll_ToBeforeFrom_ReturnsBadRequest()
    {
        var response = await ListAsync($"?from={Today:yyyy-MM-dd}&to={Today.AddDays(-1):yyyy-MM-dd}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task GetAll_SortsByAmountAndPages()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        var middle = await RecordOkAsync(invoice.Id, Cash(500_000));
        var smallest = await RecordOkAsync(invoice.Id, Cash(100_000));
        await RecordOkAsync(invoice.Id, Cash(900_000));

        var result = await ListOkAsync("?sortBy=amount&sortOrder=asc&page=1&pageSize=2");

        Assert.Equal([smallest.Id, middle.Id], result.Items.Select(p => p.Id));
        Assert.Equal(3, result.TotalItems);
    }

    [Fact]
    public async Task GetAll_OrganizationHeader_IsUsedWhenTheQueryHasNoOrganization()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        await RecordOkAsync(invoice.Id, Cash(1_000));
        var otherOrganizationId = await _client.CreateOrganizationAsync("Header Payment Org", _actorId);
        var otherPropertyId = await _client.CreatePropertyAsync(otherOrganizationId, "Header Payment Property");
        var (otherInvoice, _) = await CreateInvoiceAsync(otherPropertyId);
        var other = await RecordOkAsync(otherInvoice.Id, Cash(2_000));
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/payments");
        request.Headers.Add("X-Organization-Id", otherOrganizationId.ToString());

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await ReadDataAsync<PagedResult<PaymentResponse>>(response);
        Assert.Equal([other.Id], result.Items.Select(p => p.Id));
    }

    [Fact]
    public async Task GetAll_SearchByInvoiceNumber_TreatsWildcardsLiterally()
    {
        var (invoice, _) = await CreateInvoiceAsync();
        var payment = await RecordOkAsync(invoice.Id, Cash(1_000));

        Assert.Equal(
            [payment.Id],
            (await ListOkAsync($"?search={invoice.InvoiceNumber.ToLowerInvariant()}")).Items.Select(p => p.Id));
        Assert.Empty((await ListOkAsync("?search=%25")).Items);
    }
}
