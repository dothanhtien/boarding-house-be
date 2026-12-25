using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BoardingHouse.Api.Common;
using BoardingHouse.Application.DTOs.Auth;
using BoardingHouse.Application.DTOs.TenantPortal;
using BoardingHouse.Application.DTOs.Users;
using BoardingHouse.Application.Jobs;
using BoardingHouse.Application.Services.PaymentGateways;
using BoardingHouse.Application.Services.Security;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Domain.Organizations;
using BoardingHouse.Domain.Payments;
using BoardingHouse.Domain.Properties;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Infrastructure.Services.PaymentGateways;
using BoardingHouse.Infrastructure.Services.PaymentGateways.MoMo;
using BoardingHouse.IntegrationTests.Fixtures;

namespace BoardingHouse.IntegrationTests.Controllers;

public class MoMoPaymentsIntegrationTests(PostgresApiFactory factory)
    : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    private const string Password = "password123";

    private Guid _staffId;
    private Guid _organizationId;
    private Guid _roomId;

    public async Task InitializeAsync()
    {
        await factory.ResetAsync();

        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var staff = TestEntities.New<User>(new { FullName = "Staff", PasswordHash = "hash", CreatedBy = SentinelActors.System });
        var organization = TestEntities.New<Organization>(new { Name = "Org A", CreatedBy = staff.Id });
        var property = TestEntities.New<Property>(new { OrganizationId = organization.Id, Name = "Property A", CreatedBy = staff.Id });
        var room = TestRooms.New(propertyId: property.Id, roomNumber: "101", capacity: 4, createdBy: staff.Id);
        context.AddRange(staff, organization, property, room);
        await context.SaveChangesAsync();

        _staffId = staff.Id;
        _organizationId = organization.Id;
        _roomId = room.Id;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private static string ExtractAccessTokenCookie(HttpResponseMessage response) =>
        response.Headers.GetValues("Set-Cookie")
            .Single(h => h.StartsWith("accessToken=", StringComparison.Ordinal))
            .Split(';')[0]["accessToken=".Length..];

    private async Task<(HttpClient Client, Guid UserId)> RegisterAndLoginAsync(string fullName)
    {
        var email = $"user-{Guid.NewGuid():N}@test.com";
        var client = factory.CreateClient();
        var registerResponse = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest
        {
            Email = email,
            Phone = $"09{Random.Shared.Next(10000000, 99999999)}",
            Password = Password,
            PasswordConfirmation = Password,
            FullName = fullName
        });
        var user = (await registerResponse.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())!.Data!;

        var loginResponse = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest { Identifier = email, Password = Password });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ExtractAccessTokenCookie(loginResponse));
        return (client, user.Id);
    }

    private static async Task<T> ReadDataAsync<T>(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<ApiResponse<T>>(JsonOptions))!.Data!;

    // An active lease of the room since 2026-01-01 with the tenant as representative, and its February invoice
    private async Task<Guid> SeedInvoiceAsync(Guid tenantId, InvoiceStatus status = InvoiceStatus.Pending, decimal paidAmount = 0)
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var tenant = await context.Users.SingleAsync(u => u.Id == tenantId);
        var room = await context.Rooms.SingleAsync(r => r.Id == _roomId);
        var start = new DateOnly(2026, 1, 1);

        var lease = Lease.CreateDraft(
            _organizationId, room, previousLeaseId: null, $"HD-{Guid.NewGuid():N}"[..10], start, start.AddYears(1),
            billingDay: null, monthlyRent: 3_000_000, depositAmount: 3_000_000,
            [new TenantChange { UserId = tenantId, IsRepresentative = true }],
            new Dictionary<Guid, User> { [tenantId] = tenant }, [], DateTimeOffset.UtcNow, _staffId);
        TestEntities.Set(lease, new { Status = LeaseStatus.Active });

        var invoice = TestEntities.New<Invoice>(new
        {
            OrganizationId = _organizationId,
            LeaseId = lease.Id,
            InvoiceNumber = $"INV-2026-02-{Guid.NewGuid():N}"[..24],
            BillingMonth = BillingMonth.FromFirstDay(new DateOnly(2026, 2, 1)),
            // far ahead: the checkout's RefreshStatus must not add a late fee to these tests
            DueDate = DateOnly.FromDateTime(DateTime.UtcNow).AddYears(1),
            Subtotal = 3_000_000m,
            TotalAmount = 3_000_000m,
            PaidAmount = paidAmount,
            Status = status,
            CreatedBy = _staffId
        });
        context.AddRange(lease, invoice);
        await context.SaveChangesAsync();
        return invoice.Id;
    }

    private async Task<T> QueryAsync<T>(Func<AppDbContext, Task<T>> query)
    {
        using var scope = factory.Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private async Task ExecuteAsync(Func<AppDbContext, Task> action)
    {
        using var scope = factory.Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private Task<Payment> PaymentAsync(Guid paymentId) => QueryAsync(c => c.Payments.SingleAsync(p => p.Id == paymentId));

    private const string PartnerCode = "MOMOTEST";
    private const string AccessKey = "TESTACCESSKEY";
    private const string SecretKey = "TESTSECRETKEY0123456789";
    private const string TransId = "4088878653";
    private static readonly string[] NumericFields = ["amount", "resultCode", "transId", "responseTime"];

    private async Task ConfigureAsync(PaymentGateway gateway, string merchantCode, string secret, string? accessKey = null)
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var protector = scope.ServiceProvider.GetRequiredService<ISecretProtector>();
        context.OrganizationPaymentGateways.Add(OrganizationPaymentGateway.Create(
            _organizationId, gateway, merchantCode, protector.Protect(secret), isActive: true, _staffId,
            DateTimeOffset.UtcNow, accessKey));
        await context.SaveChangesAsync();
    }

    private Task ConfigureMoMoAsync() => ConfigureAsync(PaymentGateway.Momo, PartnerCode, SecretKey, AccessKey);

    private static Task<HttpResponseMessage> CheckoutAsync(HttpClient client, Guid invoiceId, string gateway = "momo") =>
        client.PostAsJsonAsync($"/api/me/invoices/{invoiceId}/online-payments", new { gateway });

    // A tenant with an unpaid 3,000,000 invoice, MoMo configured, and a checkout started
    private async Task<(HttpClient Client, Guid InvoiceId, Guid PaymentId)> StartCheckoutAsync()
    {
        var (client, tenantId) = await RegisterAndLoginAsync("Tenant A");
        var invoiceId = await SeedInvoiceAsync(tenantId);
        await ConfigureMoMoAsync();
        var checkout = await ReadDataAsync<MyOnlineCheckoutResponse>(await CheckoutAsync(client, invoiceId));
        return (client, invoiceId, checkout.PaymentId);
    }

    private static Dictionary<string, string> ResultFields(
        Guid paymentId, decimal amount = 3_000_000m, string resultCode = "0", string transId = TransId) => new()
        {
            ["partnerCode"] = PartnerCode,
            ["orderId"] = MoMoGateway.OrderIdOf(paymentId),
            ["requestId"] = MoMoGateway.OrderIdOf(paymentId),
            ["amount"] = decimal.ToInt64(amount).ToString(CultureInfo.InvariantCulture),
            ["orderInfo"] = "Invoice INV-2026-02",
            ["orderType"] = "momo_wallet",
            ["transId"] = transId,
            ["resultCode"] = resultCode,
            ["message"] = resultCode == "0" ? "Successful." : "Transaction denied by user.",
            ["payType"] = "qr",
            ["responseTime"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture),
            ["extraData"] = ""
        };

    private static string SignatureOf(
        Dictionary<string, string> fields, string secretKey = SecretKey, string accessKey = AccessKey) =>
        MoMoSignature.Sign(MoMoSignature.BuildData(MoMoSignature.ResultFields, fields, accessKey), secretKey);

    // Posts like MoMo does (numbers as JSON numbers); MoMo only ever gets a 204 back
    private async Task SendIpnAsync(
        Dictionary<string, string> fields, string secretKey = SecretKey, string accessKey = AccessKey)
    {
        var body = fields.ToDictionary(
            f => f.Key,
            f => NumericFields.Contains(f.Key) ? (object)long.Parse(f.Value, CultureInfo.InvariantCulture) : f.Value);
        body[MoMoSignature.SignatureField] = SignatureOf(fields, secretKey, accessKey);

        var response = await factory.CreateClient().PostAsJsonAsync("/api/payment-gateways/momo/ipn", body);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsStringAsync());
    }

    // What the frontend posts from the redirect page: MoMo's signed fields plus our invoiceId, all as strings
    private static Task<HttpResponseMessage> SendReturnAsync(HttpClient client, Dictionary<string, string> fields, Guid invoiceId)
    {
        var @params = new Dictionary<string, string>(fields)
        {
            [GatewayReturnUrl.InvoiceIdParameter] = invoiceId.ToString(),
            [MoMoSignature.SignatureField] = SignatureOf(fields)
        };
        return client.PostAsJsonAsync("/api/me/payments/momo/return", new { @params });
    }

    private Task<List<PaymentTransaction>> TransactionsAsync(PaymentTransactionType type) =>
        QueryAsync(c => c.PaymentTransactions.Where(t => t.Type == type).OrderBy(t => t.CreatedAt).ToListAsync());

    private static Dictionary<string, string> ReadJsonFields(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.EnumerateObject().ToDictionary(
            p => p.Name,
            p => p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString()! : p.Value.GetRawText());
    }

    [Fact]
    public async Task GetGateways_MoMoAndVnPayConfigured_ListsBoth()
    {
        var (client, tenantId) = await RegisterAndLoginAsync("Tenant A");
        var invoiceId = await SeedInvoiceAsync(tenantId);
        await ConfigureMoMoAsync();
        await ConfigureAsync(PaymentGateway.VnPay, "TESTCODE", "TESTSECRET0123456789");

        var gateways = await ReadDataAsync<List<MyOnlinePaymentGatewayResponse>>(
            await client.GetAsync($"/api/me/invoices/{invoiceId}/online-payment-gateways"));

        Assert.Equal([PaymentGateway.VnPay, PaymentGateway.Momo], gateways.Select(g => g.Gateway).Order());
    }

    [Fact]
    public async Task Checkout_SendsASignedOrderToMoMoAndReturnsItsPayUrl()
    {
        var (client, tenantId) = await RegisterAndLoginAsync("Tenant A");
        var invoiceId = await SeedInvoiceAsync(tenantId);
        await ConfigureMoMoAsync();

        var response = await CheckoutAsync(client, invoiceId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var checkout = await ReadDataAsync<MyOnlineCheckoutResponse>(response);
        var orderId = MoMoGateway.OrderIdOf(checkout.PaymentId);
        Assert.Equal((PaymentGateway.Momo, 3_000_000m, FakeMoMoApi.PayUrlOf(orderId)),
            (checkout.Gateway, checkout.Amount, checkout.PaymentUrl));

        var sent = ReadJsonFields(Assert.Single(factory.MoMo.RequestBodies));
        Assert.Equal(
            MoMoSignature.Sign(MoMoSignature.BuildData(MoMoSignature.CreateFields, sent, AccessKey), SecretKey),
            sent[MoMoSignature.SignatureField]);
        Assert.Equal((PartnerCode, orderId, "3000000"), (sent["partnerCode"], sent["orderId"], sent["amount"]));
        Assert.Equal($"https://app.test/payments/momo-return?invoiceId={invoiceId}", sent["redirectUrl"]);

        var payment = await PaymentAsync(checkout.PaymentId);
        Assert.Equal((PaymentStatus.Pending, PaymentMethod.Momo), (payment.Status, payment.Method));

        var transaction = Assert.Single(await TransactionsAsync(PaymentTransactionType.Checkout));
        Assert.Equal((PaymentTransactionStatus.Pending, 1), (transaction.Status, transaction.CredentialsVersion));
        Assert.DoesNotContain(SecretKey, transaction.RequestPayload!);
        Assert.DoesNotContain(sent[MoMoSignature.SignatureField], transaction.RequestPayload!);
        Assert.Equal(
            FakeMoMoApi.PayUrlOf(orderId),
            JsonSerializer.Deserialize<Dictionary<string, string>>(transaction.ResponsePayload!)!["payUrl"]);
    }

    [Fact]
    public async Task Checkout_ClickedTwice_ReturnsTheSameLinkWithoutCallingMoMoAgain()
    {
        var (client, invoiceId, paymentId) = await StartCheckoutAsync();

        var again = await ReadDataAsync<MyOnlineCheckoutResponse>(await CheckoutAsync(client, invoiceId));

        Assert.Equal(paymentId, again.PaymentId);
        Assert.Single(factory.MoMo.RequestBodies);
    }

    [Fact]
    public async Task Checkout_MoMoRefuses_VoidsThePaymentAndReturns502()
    {
        var (client, tenantId) = await RegisterAndLoginAsync("Tenant A");
        var invoiceId = await SeedInvoiceAsync(tenantId);
        await ConfigureMoMoAsync();
        factory.MoMo.Mode = FakeMoMoMode.Refuse;

        var response = await CheckoutAsync(client, invoiceId);

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        var payment = await QueryAsync(c => c.Payments.SingleAsync(p => p.Method == PaymentMethod.Momo));
        Assert.Equal(PaymentStatus.Voided, payment.Status);
        var transaction = Assert.Single(await TransactionsAsync(PaymentTransactionType.Checkout));
        Assert.Equal(PaymentTransactionStatus.Failed, transaction.Status);
        Assert.Contains(FakeMoMoApi.RefusedResultCode.ToString(), transaction.Error);

        factory.MoMo.Mode = FakeMoMoMode.Accept;
        Assert.Equal(HttpStatusCode.OK, (await CheckoutAsync(client, invoiceId)).StatusCode);
    }

    [Fact]
    public async Task Checkout_MoMoTimesOut_KeepsThePaymentPendingAndReturns502()
    {
        var (client, tenantId) = await RegisterAndLoginAsync("Tenant A");
        var invoiceId = await SeedInvoiceAsync(tenantId);
        await ConfigureMoMoAsync();
        factory.MoMo.Mode = FakeMoMoMode.Timeout;

        var response = await CheckoutAsync(client, invoiceId);

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        var payment = await QueryAsync(c => c.Payments.SingleAsync(p => p.Method == PaymentMethod.Momo));
        Assert.Equal(PaymentStatus.Pending, payment.Status);
        Assert.Equal(PaymentTransactionStatus.Failed, Assert.Single(await TransactionsAsync(PaymentTransactionType.Checkout)).Status);

        // MoMo had the order after all: its IPN still confirms the payment
        await SendIpnAsync(ResultFields(payment.Id));
        Assert.Equal(PaymentStatus.Confirmed, (await PaymentAsync(payment.Id)).Status);
    }

    [Fact]
    public async Task Checkout_MoMoNotConfigured_Returns409()
    {
        var (client, tenantId) = await RegisterAndLoginAsync("Tenant A");
        var invoiceId = await SeedInvoiceAsync(tenantId);
        await ConfigureAsync(PaymentGateway.VnPay, "TESTCODE", "TESTSECRET0123456789");

        var response = await CheckoutAsync(client, invoiceId);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Empty(factory.MoMo.RequestBodies);
    }

    [Fact]
    public async Task Checkout_WhileAVnPayPaymentIsPending_Returns409()
    {
        var (client, tenantId) = await RegisterAndLoginAsync("Tenant A");
        var invoiceId = await SeedInvoiceAsync(tenantId);
        await ConfigureMoMoAsync();
        await ConfigureAsync(PaymentGateway.VnPay, "TESTCODE", "TESTSECRET0123456789");
        Assert.Equal(HttpStatusCode.OK, (await CheckoutAsync(client, invoiceId, "vnPay")).StatusCode);

        var response = await CheckoutAsync(client, invoiceId);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Empty(factory.MoMo.RequestBodies);
    }

    [Fact]
    public async Task Ipn_Success_ConfirmsThePaymentAndPaysTheInvoice()
    {
        var (_, invoiceId, paymentId) = await StartCheckoutAsync();

        await SendIpnAsync(ResultFields(paymentId));

        var payment = await PaymentAsync(paymentId);
        Assert.Equal((PaymentStatus.Confirmed, TransId, (Guid?)null, SentinelActors.System),
            (payment.Status, payment.TransactionReference, payment.ConfirmedBy, payment.UpdatedBy));
        var invoice = await QueryAsync(c => c.Invoices.SingleAsync(i => i.Id == invoiceId));
        Assert.Equal((InvoiceStatus.Paid, 3_000_000m), (invoice.Status, invoice.PaidAmount));

        var callback = Assert.Single(await TransactionsAsync(PaymentTransactionType.Callback));
        Assert.Equal((PaymentGateway.Momo, PaymentTransactionStatus.Success, TransId, false),
            (callback.Gateway, callback.Status, callback.GatewayTransactionId, callback.NeedsReview));
        var payload = JsonSerializer.Deserialize<Dictionary<string, string>>(callback.WebhookPayload!)!;
        Assert.Equal(("***", "3000000"), (payload[MoMoSignature.SignatureField], payload["amount"]));
    }

    [Fact]
    public async Task Ipn_SameTransactionTwice_CountsOnce()
    {
        var (_, invoiceId, paymentId) = await StartCheckoutAsync();
        await SendIpnAsync(ResultFields(paymentId));

        await SendIpnAsync(ResultFields(paymentId));

        Assert.Equal(3_000_000m, await QueryAsync(c => c.Invoices.Where(i => i.Id == invoiceId).Select(i => i.PaidAmount).SingleAsync()));
        Assert.Single(await TransactionsAsync(PaymentTransactionType.Callback));
    }

    [Fact]
    public async Task Ipn_Declined_VoidsThePaymentAndANewCheckoutCanStartRightAway()
    {
        var (client, invoiceId, paymentId) = await StartCheckoutAsync();

        await SendIpnAsync(ResultFields(paymentId, resultCode: "1006"));

        Assert.Equal(PaymentStatus.Voided, (await PaymentAsync(paymentId)).Status);
        var callback = Assert.Single(await TransactionsAsync(PaymentTransactionType.Callback));
        Assert.Equal((PaymentTransactionStatus.Failed, (string?)null, false),
            (callback.Status, callback.GatewayTransactionId, callback.NeedsReview));

        var again = await ReadDataAsync<MyOnlineCheckoutResponse>(await CheckoutAsync(client, invoiceId));
        Assert.NotEqual(paymentId, again.PaymentId);
    }

    [Fact]
    public async Task Ipn_StillProcessing_KeepsThePaymentPending_ThenTheFinalResultConfirmsIt()
    {
        var (_, _, paymentId) = await StartCheckoutAsync();

        await SendIpnAsync(ResultFields(paymentId, resultCode: "7000"));

        Assert.Equal(PaymentStatus.Pending, (await PaymentAsync(paymentId)).Status);
        Assert.Equal(PaymentTransactionStatus.Pending, Assert.Single(await TransactionsAsync(PaymentTransactionType.Callback)).Status);

        await SendIpnAsync(ResultFields(paymentId));

        Assert.Equal(PaymentStatus.Confirmed, (await PaymentAsync(paymentId)).Status);
    }

    [Fact]
    public async Task Ipn_WrongSignature_ChangesNothing()
    {
        var (_, _, paymentId) = await StartCheckoutAsync();

        await SendIpnAsync(ResultFields(paymentId), secretKey: "OTHERSECRETKEY");

        Assert.Equal(PaymentStatus.Pending, (await PaymentAsync(paymentId)).Status);
        var callback = Assert.Single(await TransactionsAsync(PaymentTransactionType.Callback));
        Assert.Equal((PaymentTransactionStatus.Failed, "Invalid signature"), (callback.Status, callback.Error));
    }

    [Fact]
    public async Task Ipn_WrongAmount_DoesNotConfirmAndIsFlaggedForReview()
    {
        var (_, _, paymentId) = await StartCheckoutAsync();

        await SendIpnAsync(ResultFields(paymentId, amount: 2_999_000m));

        Assert.Equal(PaymentStatus.Pending, (await PaymentAsync(paymentId)).Status);
        var callback = Assert.Single(await TransactionsAsync(PaymentTransactionType.Callback));
        Assert.Equal((PaymentTransactionStatus.Failed, true), (callback.Status, callback.NeedsReview));
    }

    [Fact]
    public async Task Ipn_SignedWithTheAccessKeyOfTheLink_IsAcceptedAfterTheKeyChanged()
    {
        var (_, _, paymentId) = await StartCheckoutAsync();
        await ExecuteAsync(async context =>
        {
            var account = await context.OrganizationPaymentGateways.SingleAsync(g => g.Gateway == PaymentGateway.Momo);
            account.Update(PartnerCode, secretEncrypted: null, isActive: true, _staffId, DateTimeOffset.UtcNow, accessKey: "NEWACCESSKEY");
            await context.SaveChangesAsync();
        });

        await SendIpnAsync(ResultFields(paymentId), accessKey: AccessKey);

        Assert.Equal(PaymentStatus.Confirmed, (await PaymentAsync(paymentId)).Status);
    }

    [Fact]
    public async Task Ipn_UnknownOrder_IsOnlyLogged()
    {
        await SendIpnAsync(ResultFields(Guid.NewGuid()));

        Assert.Empty(await TransactionsAsync(PaymentTransactionType.Callback));
    }

    [Fact]
    public async Task Ipn_UnreadableBody_StillAnswers204()
    {
        var response = await factory.CreateClient().PostAsync(
            "/api/payment-gateways/momo/ipn", new StringContent("not json", System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await TransactionsAsync(PaymentTransactionType.Callback));
    }

    [Fact]
    public async Task Return_Valid_ConfirmsThePayment_ThenTheIpnIsAlreadyProcessed()
    {
        var (client, invoiceId, paymentId) = await StartCheckoutAsync();

        var response = await SendReturnAsync(client, ResultFields(paymentId), invoiceId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await ReadDataAsync<MyOnlinePaymentReturnResponse>(response);
        Assert.Equal((paymentId, invoiceId, GatewayCallbackOutcome.Received, PaymentStatus.Confirmed),
            (result.PaymentId, result.InvoiceId, result.Outcome, result.PaymentStatus));

        await SendIpnAsync(ResultFields(paymentId));

        Assert.Equal(PaymentTransactionStatus.Success, Assert.Single(await TransactionsAsync(PaymentTransactionType.Return)).Status);
        Assert.Empty(await TransactionsAsync(PaymentTransactionType.Callback));
        Assert.Equal(3_000_000m, await QueryAsync(c => c.Invoices.Where(i => i.Id == invoiceId).Select(i => i.PaidAmount).SingleAsync()));
    }

    [Fact]
    public async Task Return_TamperedAmount_IsRejectedBySignature()
    {
        var (client, invoiceId, paymentId) = await StartCheckoutAsync();
        var fields = ResultFields(paymentId);
        var @params = new Dictionary<string, string>(fields)
        {
            [MoMoSignature.SignatureField] = SignatureOf(fields),
            ["amount"] = "1000"
        };

        var result = await ReadDataAsync<MyOnlinePaymentReturnResponse>(
            await client.PostAsJsonAsync("/api/me/payments/momo/return", new { @params }));

        Assert.Equal((GatewayCallbackOutcome.InvalidSignature, PaymentStatus.Pending), (result.Outcome, result.PaymentStatus));
    }

    // Integration tests call the job directly: the Hangfire server is off (BackgroundJobs:Enabled = false)
    private async Task RunExpiryJobAsync()
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<VoidExpiredOnlinePaymentsJob>().RunAsync();
    }

    [Fact]
    public async Task Checkout_InvoiceAboveMoMosLimit_VoidsThePaymentWithoutCallingMoMo()
    {
        var (client, tenantId) = await RegisterAndLoginAsync("Tenant A");
        var invoiceId = await SeedInvoiceAsync(tenantId);
        await ExecuteAsync(c => c.Database.ExecuteSqlAsync(
            $"UPDATE invoices SET subtotal = 60000000, total_amount = 60000000 WHERE id = {invoiceId}"));
        await ConfigureMoMoAsync();

        var response = await CheckoutAsync(client, invoiceId);

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Empty(factory.MoMo.RequestBodies);
        var payment = await QueryAsync(c => c.Payments.SingleAsync(p => p.Method == PaymentMethod.Momo));
        Assert.Equal((PaymentStatus.Voided, 60_000_000m), (payment.Status, payment.Amount));
        var transaction = Assert.Single(await TransactionsAsync(PaymentTransactionType.Checkout));
        Assert.Equal(PaymentTransactionStatus.Failed, transaction.Status);
        Assert.Contains("allowed range", transaction.Error);
    }

    [Fact]
    public async Task Checkout_MoMoTurnedOff_Returns409WithoutCallingMoMo()
    {
        var (client, tenantId) = await RegisterAndLoginAsync("Tenant A");
        var invoiceId = await SeedInvoiceAsync(tenantId);
        await ConfigureMoMoAsync();
        await ExecuteAsync(c => c.Database.ExecuteSqlAsync(
            $"UPDATE organization_payment_gateways SET is_active = false WHERE organization_id = {_organizationId}"));

        var response = await CheckoutAsync(client, invoiceId);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Empty(factory.MoMo.RequestBodies);
        Assert.Equal(0, await QueryAsync(c => c.Payments.CountAsync()));
    }

    [Fact]
    public async Task ExpiryJob_VoidsAMoMoPaymentStillPendingAfterTheWindow()
    {
        var (_, _, paymentId) = await StartCheckoutAsync();
        await ExecuteAsync(c => c.Database.ExecuteSqlAsync(
            $"UPDATE payments SET created_at = {DateTimeOffset.UtcNow - Payment.GatewayPendingWindow - TimeSpan.FromMinutes(1)} WHERE id = {paymentId}"));

        await RunExpiryJobAsync();

        Assert.Equal(PaymentStatus.Voided, (await PaymentAsync(paymentId)).Status);
    }

    [Fact]
    public async Task Ipn_AfterTheJobVoidedThePayment_IsFlaggedForReview()
    {
        var (_, invoiceId, paymentId) = await StartCheckoutAsync();
        await ExecuteAsync(c => c.Database.ExecuteSqlAsync(
            $"UPDATE payments SET created_at = {DateTimeOffset.UtcNow - Payment.GatewayPendingWindow - TimeSpan.FromMinutes(1)} WHERE id = {paymentId}"));
        await RunExpiryJobAsync();

        await SendIpnAsync(ResultFields(paymentId));

        Assert.Equal(PaymentStatus.Voided, (await PaymentAsync(paymentId)).Status);
        Assert.Equal(0m, await QueryAsync(c => c.Invoices.Where(i => i.Id == invoiceId).Select(i => i.PaidAmount).SingleAsync()));
        var callback = Assert.Single(await TransactionsAsync(PaymentTransactionType.Callback));
        Assert.Equal((PaymentTransactionStatus.Success, true, TransId), (callback.Status, callback.NeedsReview, callback.GatewayTransactionId));
    }

    [Fact]
    public async Task Checkout_ByDefault_OffersWalletAndCards()
    {
        await StartCheckoutAsync();

        var sent = ReadJsonFields(Assert.Single(factory.MoMo.RequestBodies));
        Assert.Equal("payWithMethod", sent["requestType"]);
        Assert.Equal(
            MoMoSignature.Sign(MoMoSignature.BuildData(MoMoSignature.CreateFields, sent, AccessKey), SecretKey),
            sent[MoMoSignature.SignatureField]);
    }

    // What an operator sets while MoMo has not enabled cards for the merchants: MoMo:RequestType reaches the order
    [Fact]
    public async Task Checkout_WithWalletOnlyConfigured_SendsItSigned()
    {
        using var walletFactory = await factory.WithWebHostBuilderAsync(b => b.UseSetting("MoMo:RequestType", "captureWallet"));
        var (tenantClient, tenantId) = await RegisterAndLoginAsync("Tenant A");
        var invoiceId = await SeedInvoiceAsync(tenantId);
        await ConfigureMoMoAsync();
        // Same database, Redis and JWT secret: the token from the main host is valid on the derived one
        var walletClient = walletFactory.CreateClient();
        walletClient.DefaultRequestHeaders.Authorization = tenantClient.DefaultRequestHeaders.Authorization;

        var response = await CheckoutAsync(walletClient, invoiceId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var sent = ReadJsonFields(Assert.Single(factory.MoMo.RequestBodies));
        Assert.Equal("captureWallet", sent["requestType"]);
        Assert.Equal(
            MoMoSignature.Sign(MoMoSignature.BuildData(MoMoSignature.CreateFields, sent, AccessKey), SecretKey),
            sent[MoMoSignature.SignatureField]);
    }
}
