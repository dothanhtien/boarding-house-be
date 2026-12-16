using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BoardingHouse.Api.Common;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Auth;
using BoardingHouse.Application.DTOs.DepositReturns;
using BoardingHouse.Application.DTOs.Invoices;
using BoardingHouse.Application.DTOs.Leases;
using BoardingHouse.Application.DTOs.Organizations;
using BoardingHouse.Application.DTOs.Payments;
using BoardingHouse.Application.DTOs.Properties;
using BoardingHouse.Application.DTOs.Rooms;
using BoardingHouse.Application.DTOs.Users;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Organizations;
using BoardingHouse.Domain.Payments;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Infrastructure.Persistence.Seed;
using BoardingHouse.IntegrationTests.Fixtures;

namespace BoardingHouse.IntegrationTests.Controllers;

public class DepositReturnsControllerIntegrationTests(PostgresApiFactory factory)
    : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private readonly HttpClient _client = factory.CreateClient();

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    private const string ActorEmail = "deposit-return-actor@test.com";
    private const string Password = "password123";
    private const decimal Rent = 3_000_000;
    private const decimal Deposit = 2_000_000;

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
        await AuthenticateAsync();
        _organizationId = await CreateOrganizationAsync("Deposit Return Org");
        _propertyId = await CreatePropertyAsync(_organizationId, "Deposit Return Property");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Create_ActiveLease_Returns409()
    {
        var lease = await CreateActiveLeaseAsync();
        await PayAsync(await CreateInvoiceAsync(lease.Id, PreviousMonth));

        var response = await CreateAsync(lease.Id);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(DepositReturn.LeaseNotEndedMessage, await ReadTitleAsync(response));
    }

    [Fact]
    public async Task Create_DepositInvoiceNotPaid_Returns409()
    {
        var lease = await CreateActiveLeaseAsync();
        var invoice = await CreateInvoiceAsync(lease.Id, PreviousMonth);
        await TerminateAsync(lease.Id);

        var response = await CreateAsync(lease.Id);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(DepositReturn.DepositUnpaidMessage(invoice.InvoiceNumber), await ReadTitleAsync(response));
    }

    [Fact]
    public async Task Create_NoDepositOnTheLease_Returns409()
    {
        var lease = await CreateActiveLeaseAsync(deposit: 0);
        await PayAsync(await CreateInvoiceAsync(lease.Id, PreviousMonth));
        await TerminateAsync(lease.Id);

        var response = await CreateAsync(lease.Id);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(DepositReturn.DepositNotCollectedMessage, await ReadTitleAsync(response));
    }

    [Fact]
    public async Task Create_EndedLease_OpensPendingWithTheUnpaidInvoices()
    {
        var lease = await CreateActiveLeaseAsync();
        await PayAsync(await CreateInvoiceAsync(lease.Id, PreviousMonth));
        var unpaid = await CreateInvoiceAsync(lease.Id, CurrentMonth);
        await TerminateAsync(lease.Id);

        var response = await CreateAsync(lease.Id, new CreateDepositReturnRequest
        {
            DeductionAmount = 500_000,
            DeductionReason = "Broken window",
            Note = "Keys returned"
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var depositReturn = await ReadDataAsync<DepositReturnDetailResponse>(response);
        Assert.Equal(DepositReturnStatus.Pending, depositReturn.Status);
        Assert.Equal(_organizationId, depositReturn.OrganizationId);
        Assert.Equal(lease.Id, depositReturn.LeaseId);
        Assert.Equal(Deposit, depositReturn.DepositOriginal);
        Assert.Equal(500_000, depositReturn.DeductionAmount);
        Assert.Equal("Broken window", depositReturn.DeductionReason);
        Assert.Null(depositReturn.PaymentId);
        var unpaidInvoice = Assert.Single(depositReturn.UnpaidInvoices);
        Assert.Equal(unpaid.Id, unpaidInvoice.Id);
        Assert.Equal(unpaid.TotalAmount, unpaidInvoice.RemainingAmount);
        Assert.Equal(Math.Min(unpaid.TotalAmount, Deposit), depositReturn.SuggestedDeduction);
        Assert.Equal(0, depositReturn.UninvoicedReadingCount);
    }

    [Fact]
    public async Task Create_RenewalChain_TheLastLeaseReturnsTheRootDeposit()
    {
        var root = await CreateActiveLeaseAsync();
        await PayAsync(await CreateInvoiceAsync(root.Id, PreviousMonth));
        var rootLeftDate = PreviousMonth.AddDays(9);
        await TerminateAsync(root.Id, rootLeftDate);

        var renewal = await CreateActiveLeaseAsync(
            roomId: root.RoomId, startDate: rootLeftDate.AddDays(1), deposit: 0, previousLeaseId: root.Id);
        await TerminateAsync(renewal.Id);

        var onRoot = await CreateAsync(root.Id);
        Assert.Equal(HttpStatusCode.Conflict, onRoot.StatusCode);
        Assert.Equal(DepositReturn.LeaseRenewedMessage, await ReadTitleAsync(onRoot));

        var onRenewal = await CreateOkAsync(renewal.Id);
        Assert.Equal(Deposit, onRenewal.DepositOriginal);
    }

    [Fact]
    public async Task Create_LeaseWithADraftRenewal_Returns409()
    {
        var leaseId = await CreateEndedLeaseWithPaidDepositAsync();
        Assert.Equal(HttpStatusCode.Created, (await CreateRenewalAsync(leaseId)).StatusCode);

        var response = await CreateAsync(leaseId);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(DepositReturn.DraftRenewalMessage, await ReadTitleAsync(response));
    }

    [Fact]
    public async Task DeletedRoom_ReturnOpensStaysVisibleAndCanBeCompleted()
    {
        var leaseId = await CreateEndedLeaseWithPaidDepositAsync();
        var roomId = (await ReadDataAsync<LeaseResponse>(await _client.GetAsync($"/api/leases/{leaseId}"))).RoomId;
        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"/api/rooms/{roomId}")).StatusCode);

        var created = await CreateOkAsync(leaseId);

        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync($"/api/deposit-returns/{created.Id}")).StatusCode);
        var page = await ReadDataAsync<PagedResult<DepositReturnResponse>>(
            await _client.GetAsync($"/api/deposit-returns?organizationId={_organizationId}&propertyId={created.PropertyId}"));
        Assert.Equal(created.Id, Assert.Single(page.Items).Id);

        var response = await CompleteAsync(created.Id, CashNow());
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(DepositReturnStatus.Completed, (await ReadDataAsync<DepositReturnDetailResponse>(response)).Status);
    }

    [Fact]
    public async Task VoidPendingPaymentOfTheDepositInvoice_WhileTheDepositIsReturned_Voids()
    {
        var lease = await CreateActiveLeaseAsync();
        var invoice = await CreateInvoiceAsync(lease.Id, PreviousMonth);
        var pendingId = await RecordPendingPaymentAsync(invoice.Id, 100_000);
        await PayAsync(invoice);
        await TerminateAsync(lease.Id);
        await CreateOkAsync(lease.Id);

        Assert.Equal(HttpStatusCode.OK, (await VoidAsync(pendingId)).StatusCode);
    }

    [Fact]
    public async Task Create_DiscountedDepositInvoice_CollectsTheDepositLessTheDiscount()
    {
        var lease = await CreateActiveLeaseAsync();
        await PayAsync(await CreateInvoiceAsync(lease.Id, PreviousMonth, discount: 500_000));
        await TerminateAsync(lease.Id);

        var created = await CreateOkAsync(lease.Id);

        Assert.Equal(Deposit - 500_000, created.DepositOriginal);
    }

    [Fact]
    public async Task VoidDepositPayment_WhileTheDepositIsReturned_Returns409_ButAfterCancelVoids()
    {
        var lease = await CreateActiveLeaseAsync();
        var paymentId = await PayAsync(await CreateInvoiceAsync(lease.Id, PreviousMonth));
        await TerminateAsync(lease.Id);
        var created = await CreateOkAsync(lease.Id);

        var voided = await VoidAsync(paymentId);
        Assert.Equal(HttpStatusCode.Conflict, voided.StatusCode);
        Assert.Equal(DepositReturn.DepositReturnedMessage, await ReadTitleAsync(voided));

        Assert.Equal(HttpStatusCode.OK, (await _client.PostAsync($"/api/deposit-returns/{created.Id}/cancel", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await VoidAsync(paymentId)).StatusCode);
    }

    [Fact]
    public async Task GetAll_FiltersByLeaseAndHidesOtherOrganizations()
    {
        var leaseId = await CreateEndedLeaseWithPaidDepositAsync();
        var mine = await CreateOkAsync(leaseId);
        await CreateOkAsync(await CreateEndedLeaseWithPaidDepositAsync());

        var response = await _client.GetAsync($"/api/deposit-returns?organizationId={_organizationId}&leaseId={leaseId}&status=pending");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await ReadDataAsync<PagedResult<DepositReturnResponse>>(response);
        var item = Assert.Single(page.Items);
        Assert.Equal(mine.Id, item.Id);
        Assert.Equal(Deposit, item.DepositOriginal);

        var otherAdmin = await CreateOtherOrganizationAdminClientAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await otherAdmin.GetAsync($"/api/deposit-returns/{mine.Id}")).StatusCode);
        var otherPage = await ReadDataAsync<PagedResult<DepositReturnResponse>>(await otherAdmin.GetAsync("/api/deposit-returns"));
        Assert.Empty(otherPage.Items);
    }

    [Fact]
    public async Task Create_SecondLiveReturn_Returns409_ButAfterCancelOpensAgain()
    {
        var leaseId = await CreateEndedLeaseWithPaidDepositAsync();
        var first = await CreateOkAsync(leaseId);

        var second = await CreateAsync(leaseId);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal(DepositReturn.AlreadyOpenMessage, await ReadTitleAsync(second));

        var cancel = await _client.PostAsync($"/api/deposit-returns/{first.Id}/cancel", null);
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        Assert.Equal(DepositReturnStatus.Cancelled, (await ReadDataAsync<DepositReturnDetailResponse>(cancel)).Status);

        Assert.Equal(HttpStatusCode.Created, (await CreateAsync(leaseId)).StatusCode);
    }

    [Fact]
    public async Task Update_PatchesOnlyTheSentFields()
    {
        var leaseId = await CreateEndedLeaseWithPaidDepositAsync();
        var created = await CreateOkAsync(leaseId, new CreateDepositReturnRequest { DeductionAmount = 0, Note = "Keys returned" });

        var response = await _client.PatchAsync(
            $"/api/deposit-returns/{created.Id}",
            JsonContent.Create(new { deductionAmount = 300_000, deductionReason = "Cleaning" }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await ReadDataAsync<DepositReturnDetailResponse>(response);
        Assert.Equal(300_000, updated.DeductionAmount);
        Assert.Equal("Cleaning", updated.DeductionReason);
        Assert.Equal("Keys returned", updated.Note);
    }

    [Fact]
    public async Task Update_DeductionAboveDeposit_Returns400()
    {
        var leaseId = await CreateEndedLeaseWithPaidDepositAsync();
        var created = await CreateOkAsync(leaseId);

        var response = await _client.PatchAsync(
            $"/api/deposit-returns/{created.Id}",
            JsonContent.Create(new { deductionAmount = Deposit + 1, deductionReason = "Damage" }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Complete_RecordsAConfirmedRefundHiddenFromThePaymentList()
    {
        var leaseId = await CreateEndedLeaseWithPaidDepositAsync();
        var created = await CreateOkAsync(leaseId, new CreateDepositReturnRequest
        {
            DeductionAmount = 500_000,
            DeductionReason = "Broken window"
        });
        var paymentsBefore = await ListPaymentsAsync();

        var response = await CompleteAsync(created.Id, new CompleteDepositReturnRequest
        {
            ReturnedAmount = Deposit - 500_000,
            Method = PaymentMethod.BankTransfer,
            ReturnedAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            TransactionReference = "FT-REFUND-01"
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var completed = await ReadDataAsync<DepositReturnDetailResponse>(response);
        Assert.Equal(DepositReturnStatus.Completed, completed.Status);
        Assert.Equal(Deposit - 500_000, completed.ReturnedAmount);
        Assert.Equal(_actorId, completed.ProcessedBy);
        Assert.NotNull(completed.PaymentId);
        Assert.Equal(PaymentMethod.BankTransfer, completed.PaymentMethod);
        Assert.Equal("FT-REFUND-01", completed.TransactionReference);
        Assert.Empty(completed.UnpaidInvoices);

        using (var scope = factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var payment = await context.Payments.SingleAsync(p => p.Id == completed.PaymentId);
            Assert.Equal(created.Id, payment.DepositReturnId);
            Assert.Null(payment.InvoiceId);
            Assert.Equal(PaymentStatus.Confirmed, payment.Status);
            Assert.Equal(Deposit - 500_000, payment.Amount);
        }

        Assert.Equal(paymentsBefore, await ListPaymentsAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/payments/{completed.PaymentId}")).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await _client.PostAsJsonAsync(
                $"/api/payments/{completed.PaymentId}/void", new VoidPaymentRequest { Reason = "Wrong" }, JsonOptions)).StatusCode);
    }

    [Fact]
    public async Task Complete_WholeDepositDeducted_RecordsNoPayment()
    {
        var leaseId = await CreateEndedLeaseWithPaidDepositAsync();
        var created = await CreateOkAsync(leaseId, new CreateDepositReturnRequest
        {
            DeductionAmount = Deposit,
            DeductionReason = "Unpaid rent"
        });

        var response = await CompleteAsync(created.Id, new CompleteDepositReturnRequest
        {
            ReturnedAmount = 0,
            ReturnedAt = DateTimeOffset.UtcNow.AddMinutes(-1)
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var completed = await ReadDataAsync<DepositReturnDetailResponse>(response);
        Assert.Equal(0, completed.ReturnedAmount);
        Assert.Null(completed.PaymentId);
    }

    [Fact]
    public async Task Complete_DeductionChangedSinceReview_Returns409()
    {
        var leaseId = await CreateEndedLeaseWithPaidDepositAsync();
        var created = await CreateOkAsync(leaseId);
        var patch = await _client.PatchAsync(
            $"/api/deposit-returns/{created.Id}",
            JsonContent.Create(new { deductionAmount = 300_000, deductionReason = "Cleaning" }));
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);

        var response = await CompleteAsync(created.Id, CashNow());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(DepositReturn.ReturnedAmountChangedMessage, await ReadTitleAsync(response));
    }

    [Fact]
    public async Task Complete_Twice_Returns409()
    {
        var leaseId = await CreateEndedLeaseWithPaidDepositAsync();
        var created = await CreateOkAsync(leaseId);
        Assert.Equal(HttpStatusCode.OK, (await CompleteAsync(created.Id, CashNow())).StatusCode);

        var response = await CompleteAsync(created.Id, CashNow());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(DepositReturn.NotPendingMessage, await ReadTitleAsync(response));
    }

    [Fact]
    public async Task Complete_GatewayMethod_Returns400()
    {
        var leaseId = await CreateEndedLeaseWithPaidDepositAsync();
        var created = await CreateOkAsync(leaseId);

        var response = await CompleteAsync(created.Id, new CompleteDepositReturnRequest
        {
            ReturnedAmount = Deposit,
            Method = PaymentMethod.VnPay,
            ReturnedAt = DateTimeOffset.UtcNow
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Complete_OrganizationStaff_Returns403_ButStaffCanOpenAndCancel()
    {
        var leaseId = await CreateEndedLeaseWithPaidDepositAsync();
        var staff = await CreateOrganizationMemberClientAsync(_organizationId, RoleSlugs.OrganizationStaff);

        var created = await staff.PostAsJsonAsync(
            $"/api/leases/{leaseId}/deposit-returns", new CreateDepositReturnRequest(), JsonOptions);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await ReadDataAsync<DepositReturnDetailResponse>(created)).Id;

        var complete = await staff.PostAsJsonAsync($"/api/deposit-returns/{id}/complete", CashNow(), JsonOptions);
        Assert.Equal(HttpStatusCode.Forbidden, complete.StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await staff.PostAsync($"/api/deposit-returns/{id}/cancel", null)).StatusCode);
    }

    [Fact]
    public async Task CreateRenewal_LeaseWithLiveDepositReturn_Returns409()
    {
        var leaseId = await CreateEndedLeaseWithPaidDepositAsync();
        await CreateOkAsync(leaseId);

        var response = await CreateRenewalAsync(leaseId);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(DepositReturn.RenewedAfterReturnMessage, await ReadTitleAsync(response));
    }

    private Task<HttpResponseMessage> CreateAsync(Guid leaseId, CreateDepositReturnRequest? request = null) =>
        _client.PostAsJsonAsync(
            $"/api/leases/{leaseId}/deposit-returns", request ?? new CreateDepositReturnRequest(), JsonOptions);

    private async Task<DepositReturnDetailResponse> CreateOkAsync(Guid leaseId, CreateDepositReturnRequest? request = null)
    {
        var response = await CreateAsync(leaseId, request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await ReadDataAsync<DepositReturnDetailResponse>(response);
    }

    private async Task<Guid> CreateEndedLeaseWithPaidDepositAsync()
    {
        var lease = await CreateActiveLeaseAsync();
        await PayAsync(await CreateInvoiceAsync(lease.Id, PreviousMonth));
        await TerminateAsync(lease.Id);
        return lease.Id;
    }

    private async Task<LeaseResponse> CreateActiveLeaseAsync(
        Guid? roomId = null, DateOnly? startDate = null, decimal deposit = Deposit, Guid? previousLeaseId = null)
    {
        var (tenantId, _) = await RegisterUserAsync("Deposit Tenant");

        var leaseResponse = await _client.PostAsJsonAsync("/api/leases", new CreateLeaseRequest
        {
            RoomId = roomId ?? await CreateRoomAsync($"{101 + _roomCount++}"),
            PreviousLeaseId = previousLeaseId,
            StartDate = startDate ?? PreviousMonth,
            MonthlyRent = Rent,
            DepositAmount = deposit,
            Tenants = [new CreateLeaseTenantRequest { UserId = tenantId, IsRepresentative = true }]
        }, JsonOptions);
        Assert.Equal(HttpStatusCode.Created, leaseResponse.StatusCode);
        var lease = await ReadDataAsync<LeaseResponse>(leaseResponse);

        var activateResponse = await _client.PostAsync($"/api/leases/{lease.Id}/activate", null);
        Assert.Equal(HttpStatusCode.OK, activateResponse.StatusCode);

        return lease;
    }

    // Due 30 days ahead so the payment refresh cannot make it OVERDUE (no late fee changes the total)
    private async Task<InvoiceDetailResponse> CreateInvoiceAsync(Guid leaseId, DateOnly month, decimal discount = 0)
    {
        var response = await _client.PostAsJsonAsync("/api/invoices", new CreateInvoiceRequest
        {
            LeaseId = leaseId,
            BillingMonth = month,
            DiscountAmount = discount,
            DiscountReason = discount > 0 ? "Promotion" : null
        }, JsonOptions);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var invoice = await ReadDataAsync<InvoiceDetailResponse>(response);

        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var entity = await context.Invoices.SingleAsync(i => i.Id == invoice.Id);
        TestEntities.Set(entity, new { DueDate = Today.AddDays(30) });
        await context.SaveChangesAsync();

        return invoice;
    }

    private async Task<Guid> PayAsync(InvoiceDetailResponse invoice)
    {
        var response = await _client.PostAsJsonAsync($"/api/invoices/{invoice.Id}/payments", new RecordPaymentRequest
        {
            Amount = invoice.TotalAmount,
            Method = PaymentMethod.Cash,
            PaymentDate = DateTimeOffset.UtcNow.AddMinutes(-1),
            Confirm = true
        }, JsonOptions);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadDataAsync<PaymentResponse>(response)).Id;
    }

    private async Task<Guid> RecordPendingPaymentAsync(Guid invoiceId, decimal amount)
    {
        var response = await _client.PostAsJsonAsync($"/api/invoices/{invoiceId}/payments", new RecordPaymentRequest
        {
            Amount = amount,
            Method = PaymentMethod.BankTransfer,
            PaymentDate = DateTimeOffset.UtcNow.AddMinutes(-1)
        }, JsonOptions);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadDataAsync<PaymentResponse>(response)).Id;
    }

    private Task<HttpResponseMessage> VoidAsync(Guid paymentId) =>
        _client.PostAsJsonAsync($"/api/payments/{paymentId}/void", new VoidPaymentRequest { Reason = "Bounced" }, JsonOptions);

    private async Task TerminateAsync(Guid leaseId, DateOnly? leftDate = null)
    {
        var response = await _client.PostAsJsonAsync(
            $"/api/leases/{leaseId}/terminate", new TerminateLeaseRequest { Reason = "Moving out", LeftDate = leftDate }, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static string ExtractAccessTokenCookie(HttpResponseMessage response)
    {
        var setCookieHeader = response.Headers.GetValues("Set-Cookie")
            .Single(h => h.StartsWith("accessToken=", StringComparison.Ordinal));

        return setCookieHeader.Split(';')[0]["accessToken=".Length..];
    }

    private async Task AuthenticateAsync()
    {
        var registerResponse = await _client.PostAsJsonAsync("/api/auth/register", new RegisterRequest
        {
            Email = ActorEmail,
            Phone = "0900000095",
            Password = Password,
            PasswordConfirmation = Password,
            FullName = "Deposit Return Actor"
        });
        var actor = (await registerResponse.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())!.Data!;

        await factory.GrantPlatformAdminRoleAsync(actor.Id);

        var loginResponse = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest { Identifier = ActorEmail, Password = Password });
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ExtractAccessTokenCookie(loginResponse));
        _actorId = actor.Id;
    }

    private async Task<HttpClient> LoginAsync(string email)
    {
        var client = factory.CreateClient();
        var loginResponse = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest { Identifier = email, Password = Password });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ExtractAccessTokenCookie(loginResponse));
        return client;
    }

    private async Task<(Guid UserId, string Email)> RegisterUserAsync(string fullName)
    {
        var email = $"user-{Guid.NewGuid():N}@test.com";
        var response = await factory.CreateClient().PostAsJsonAsync("/api/auth/register", new RegisterRequest
        {
            Email = email,
            Phone = $"09{Random.Shared.Next(10000000, 99999999)}",
            Password = Password,
            PasswordConfirmation = Password,
            FullName = fullName
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var user = (await response.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())!.Data!;
        return (user.Id, email);
    }

    private async Task<Guid> CreateOrganizationAsync(string name)
    {
        var response = await _client.PostAsJsonAsync("/api/organizations", new CreateOrganizationRequest { Name = name, OwnerId = _actorId });
        return (await response.Content.ReadFromJsonAsync<ApiResponse<OrganizationResponse>>())!.Data!.Id;
    }

    private async Task<Guid> CreatePropertyAsync(Guid organizationId, string name)
    {
        var response = await _client.PostAsJsonAsync("/api/properties", new CreatePropertyRequest { OrganizationId = organizationId, Name = name });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ApiResponse<PropertyResponse>>())!.Data!.Id;
    }

    private async Task<Guid> CreateRoomAsync(string roomNumber)
    {
        var response = await _client.PostAsJsonAsync("/api/rooms", new CreateRoomRequest
        {
            PropertyId = _propertyId,
            RoomNumber = roomNumber,
            MonthlyRent = Rent,
            DepositAmount = Deposit,
            Capacity = 3
        }, JsonOptions);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ApiResponse<RoomResponse>>(JsonOptions))!.Data!.Id;
    }

    private async Task<HttpClient> CreateOtherOrganizationAdminClientAsync()
    {
        var (memberId, email) = await RegisterUserAsync("Other Org Admin");

        using (var scope = factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await RbacSeeder.SeedAsync(context);

            var organization = TestEntities.New<Organization>(new { Name = $"Other Org {Guid.NewGuid()}", CreatedBy = SentinelActors.System });
            context.Organizations.Add(organization);
            await context.SaveChangesAsync();

            var role = await context.Roles.SingleAsync(r => r.Slug == RoleSlugs.OrganizationAdmin);
            context.OrganizationMembers.Add(OrganizationMember.Create(organization.Id, memberId, role, SentinelActors.System));
            await context.SaveChangesAsync();
        }

        return await LoginAsync(email);
    }

    private static async Task<T> ReadDataAsync<T>(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<ApiResponse<T>>(JsonOptions))!.Data!;

    private static async Task<string?> ReadTitleAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("title").GetString();
    }

    // The whole deposit, as CreateOkAsync opens a return without deduction
    private static CompleteDepositReturnRequest CashNow() => new()
    {
        ReturnedAmount = Deposit,
        Method = PaymentMethod.Cash,
        ReturnedAt = DateTimeOffset.UtcNow.AddMinutes(-1)
    };

    private Task<HttpResponseMessage> CompleteAsync(Guid id, CompleteDepositReturnRequest request) =>
        _client.PostAsJsonAsync($"/api/deposit-returns/{id}/complete", request, JsonOptions);

    private async Task<int> ListPaymentsAsync()
    {
        var response = await _client.GetAsync($"/api/payments?organizationId={_organizationId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await ReadDataAsync<PagedResult<PaymentResponse>>(response)).TotalItems;
    }

    private async Task<HttpClient> CreateOrganizationMemberClientAsync(Guid organizationId, string roleSlug)
    {
        var (memberId, email) = await RegisterUserAsync("Organization Member");

        using (var scope = factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await RbacSeeder.SeedAsync(context);

            var role = await context.Roles.SingleAsync(r => r.Slug == roleSlug);
            context.OrganizationMembers.Add(OrganizationMember.Create(organizationId, memberId, role, SentinelActors.System));
            await context.SaveChangesAsync();
        }

        return await LoginAsync(email);
    }

    private async Task<HttpResponseMessage> CreateRenewalAsync(Guid leaseId)
    {
        var roomId = (await ReadDataAsync<LeaseResponse>(await _client.GetAsync($"/api/leases/{leaseId}"))).RoomId;
        var tenantId = (await RegisterUserAsync("Renewal Tenant")).UserId;

        return await _client.PostAsJsonAsync("/api/leases", new CreateLeaseRequest
        {
            RoomId = roomId,
            PreviousLeaseId = leaseId,
            StartDate = Today,
            MonthlyRent = Rent,
            DepositAmount = 0,
            Tenants = [new CreateLeaseTenantRequest { UserId = tenantId, IsRepresentative = true }]
        }, JsonOptions);
    }
}
