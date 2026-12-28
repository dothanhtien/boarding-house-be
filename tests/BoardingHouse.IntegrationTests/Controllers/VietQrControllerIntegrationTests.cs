using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.DTOs.Organizations;
using BoardingHouse.Application.DTOs.VietQr;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Domain.Organizations;
using BoardingHouse.Domain.VietQr;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.IntegrationTests.Fixtures;
using static BoardingHouse.IntegrationTests.Fixtures.TestJson;

namespace BoardingHouse.IntegrationTests.Controllers;

public class VietQrControllerIntegrationTests(PostgresApiFactory factory)
    : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private readonly HttpClient _client = factory.CreateClient();

    private Guid _invoiceId;
    private Guid _organizationId;

    public async Task InitializeAsync()
    {
        await factory.ResetAsync();
        await factory.LoginAsPlatformAdminAsync(_client);

        // Unpaid 2,000,000 invoice INV-2026-11-0001 of a draft lease, in an organization with no settings yet
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (_invoiceId, _, _) = await TestInvoices.SeedAsync(context);
        _organizationId = await context.Invoices
            .Where(i => i.Id == _invoiceId)
            .Select(i => i.OrganizationId)
            .SingleAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    // Admin of a brand-new organization: can read invoices, but not in _organizationId
    private async Task ConfigureBankAccountAsync(string bankBin = "970422", string accountNumber = "0123456789")
    {
        var response = await _client.PatchAsJsonAsync($"/api/organizations/{_organizationId}/settings", new UpdateOrganizationSettingsRequest
        {
            BankBin = bankBin,
            BankAccountNumber = accountNumber,
            BankAccountName = "NGUYEN VAN A"
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private async Task SetInvoiceAsync(object values)
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var invoice = await context.Invoices.SingleAsync(i => i.Id == _invoiceId);
        TestEntities.Set(invoice, values);
        await context.SaveChangesAsync();
    }

    private Task<HttpResponseMessage> GetPaymentQrAsync(Guid? invoiceId = null, HttpClient? client = null) =>
        (client ?? _client).GetAsync($"/api/invoices/{invoiceId ?? _invoiceId}/payment-qr");

    [Fact]
    public async Task GetBanks_ReturnsEverySupportedBankInOrder()
    {
        var response = await _client.GetAsync("/api/vietqr/banks");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var banks = await ReadDataAsync<List<VietQrBankResponse>>(response);
        Assert.Equal(VietQrBanks.All.Select(b => b.Bin), banks.Select(b => b.Bin));
        Assert.Contains(banks, b => b is { Bin: "970436", Code: "VCB", ShortName: "Vietcombank" });
    }

    [Fact]
    public async Task GetBanks_UsesCamelCaseFields()
    {
        var response = await _client.GetAsync("/api/vietqr/banks");

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var first = document.RootElement.GetProperty("data")[0];
        Assert.Equal("970415", first.GetProperty("bin").GetString());
        Assert.Equal("ICB", first.GetProperty("code").GetString());
        Assert.Equal("VietinBank", first.GetProperty("shortName").GetString());
    }

    [Fact]
    public async Task GetBanks_UserWithoutAnyRole_ReturnsOk()
    {
        var (client, _) = await factory.RegisterAndLoginAsync("No Role");

        var response = await client.GetAsync("/api/vietqr/banks");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task GetBanks_WithoutAuthentication_ReturnsUnauthorized()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/vietqr/banks");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private const string SeededInvoicePayload =
        "00020101021238540010A00000072701240006970422011001234567890208QRIBFTTA5303704540720000005802VN62170813INV2026110001630465D9";

    [Fact]
    public async Task GetPaymentQr_PendingInvoice_ReturnsTheWholeAmount()
    {
        await ConfigureBankAccountAsync();

        var response = await GetPaymentQrAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var qr = await ReadDataAsync<InvoicePaymentQrResponse>(response);
        Assert.Equal(_invoiceId, qr.InvoiceId);
        Assert.Equal("INV-2026-11-0001", qr.InvoiceNumber);
        Assert.Equal(SeededInvoicePayload, qr.Payload);
        Assert.Equal(2_000_000m, qr.Amount);
        Assert.Equal("INV2026110001", qr.TransferContent);
        Assert.Equal(("970422", "MB", "MBBank"), (qr.BankBin, qr.BankCode, qr.BankShortName));
        Assert.Equal(("0123456789", "NGUYEN VAN A"), (qr.AccountNumber, qr.AccountName));
    }

    [Fact]
    public async Task GetPaymentQr_AfterAPartialPayment_ReturnsTheRemainingAmount()
    {
        await ConfigureBankAccountAsync();
        await SetInvoiceAsync(new { PaidAmount = 500_000m, Status = InvoiceStatus.Partial });

        var response = await GetPaymentQrAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var qr = await ReadDataAsync<InvoicePaymentQrResponse>(response);
        Assert.Equal(1_500_000m, qr.Amount);
        Assert.Contains("54071500000", qr.Payload);
    }

    [Fact]
    public async Task GetPaymentQr_DoesNotWriteTheInvoice()
    {
        await ConfigureBankAccountAsync();

        var response = await GetPaymentQrAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var invoice = await context.Invoices.AsNoTracking().SingleAsync(i => i.Id == _invoiceId);
        Assert.Equal((InvoiceStatus.Pending, (DateTimeOffset?)null), (invoice.Status, invoice.UpdatedAt));
    }

    [Theory]
    [InlineData(InvoiceStatus.Paid, 2_000_000, Invoice.AlreadyPaidMessage)]
    [InlineData(InvoiceStatus.Cancelled, 0, Invoice.CancelledMessage)]
    [InlineData(InvoiceStatus.Partial, 1_999_999.5, Invoice.NothingLeftToPayMessage)]
    public async Task GetPaymentQr_InvoiceThatCannotTakeATransfer_ReturnsConflict(InvoiceStatus status, decimal paidAmount, string title)
    {
        await ConfigureBankAccountAsync();
        await SetInvoiceAsync(new { Status = status, PaidAmount = paidAmount });

        var response = await GetPaymentQrAsync();

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(title, await ReadTitleAsync(response));
    }

    [Fact]
    public async Task GetPaymentQr_OrganizationWithoutSettings_ReturnsConflict()
    {
        var response = await GetPaymentQrAsync();

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(OrganizationSettings.BankAccountNotConfiguredMessage, await ReadTitleAsync(response));
    }

    [Fact]
    public async Task GetPaymentQr_SettingsWithoutBankBin_ReturnsConflict()
    {
        var settingsResponse = await _client.PatchAsJsonAsync($"/api/organizations/{_organizationId}/settings", new UpdateOrganizationSettingsRequest
        {
            BankAccountNumber = "0123456789",
            BankName = "MB Bank"
        });
        Assert.Equal(HttpStatusCode.OK, settingsResponse.StatusCode);

        var response = await GetPaymentQrAsync();

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(OrganizationSettings.BankAccountNotConfiguredMessage, await ReadTitleAsync(response));
    }

    [Fact]
    public async Task GetPaymentQr_UnknownInvoice_ReturnsNotFound()
    {
        var id = Guid.NewGuid();

        var response = await GetPaymentQrAsync(id);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(NotFoundMessages.Invoice(id), await ReadTitleAsync(response));
    }

    [Fact]
    public async Task GetPaymentQr_InvoiceOfAnotherOrganization_ReturnsNotFound()
    {
        await ConfigureBankAccountAsync();
        var (client, _) = await factory.CreateOtherOrganizationMemberClientAsync();

        var response = await GetPaymentQrAsync(client: client);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetPaymentQr_OrganizationStaff_ReturnsOk()
    {
        await ConfigureBankAccountAsync();
        var client = await factory.CreateOrganizationMemberClientAsync(_organizationId, RoleSlugs.OrganizationStaff);

        var response = await GetPaymentQrAsync(client: client);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task GetPaymentQr_UserWithoutInvoiceRead_ReturnsForbidden()
    {
        await ConfigureBankAccountAsync();
        var (client, _) = await factory.RegisterAndLoginAsync("No Role");

        var response = await GetPaymentQrAsync(client: client);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task GetPaymentQr_WithoutAuthentication_ReturnsUnauthorized()
    {
        using var client = factory.CreateClient();

        var response = await GetPaymentQrAsync(client: client);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
