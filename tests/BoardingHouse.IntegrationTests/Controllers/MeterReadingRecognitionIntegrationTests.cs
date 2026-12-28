using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BoardingHouse.Api.Common;
using BoardingHouse.Application.DTOs.UtilityReadings;
using BoardingHouse.Application.DTOs.UtilityServices;
using BoardingHouse.Application.Services;
using BoardingHouse.Application.Services.MeterReadings;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Utilities;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static BoardingHouse.IntegrationTests.Fixtures.TestJson;

namespace BoardingHouse.IntegrationTests.Controllers;

public class MeterReadingRecognitionIntegrationTests(PostgresApiFactory factory)
    : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private static readonly byte[] PngBytes =
        [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0x0D, 0x49, 0x48, 0x44, 0x52];

    private readonly HttpClient _client = factory.CreateClient();

    private Guid _propertyId;
    private Guid _roomId;
    private Guid _electricityId;

    public async Task InitializeAsync()
    {
        await factory.ResetAsync();
        var adminId = await factory.LoginAsPlatformAdminAsync(_client);
        var organizationId = await _client.CreateOrganizationAsync("Meter Photo Org", adminId);
        _propertyId = await _client.CreatePropertyAsync(organizationId, "Meter Photo Property");
        _roomId = await _client.CreateRoomAsync(_propertyId, "101");
        _electricityId = await CreateServiceAsync("Electricity", UtilityBillingMethod.Metered);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Recognize_FirstReading_SuggestsTheValueAndStoresNothing()
    {
        factory.MeterReadings.Result = new RecognizedMeterReading(1234, IsReliable: true);

        var suggestion = await RecognizeOkAsync();

        Assert.Equal(new RecognizeUtilityReadingResponse
        {
            ServiceId = _electricityId,
            SuggestedValue = 1234,
            Confidence = MeterReadingConfidence.High
        }, suggestion);
        Assert.Equal(new MeterFrame(785, 960, 383, 76), factory.MeterReadings.LastFrame);
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await context.UtilityReadings.AnyAsync());
        Assert.False(await context.MediaAssets.AnyAsync());
        Assert.Empty(factory.Storage.Files);
    }

    [Fact]
    public async Task Recognize_LowerThanTheLatestReading_ReturnsTheIssueAndThePreviousValue()
    {
        await RecordAsync(1500);
        factory.MeterReadings.Result = new RecognizedMeterReading(1234, IsReliable: true);

        var suggestion = await RecognizeOkAsync();

        Assert.Equal(new RecognizeUtilityReadingResponse
        {
            ServiceId = _electricityId,
            SuggestedValue = 1234,
            Confidence = MeterReadingConfidence.Low,
            Issue = MeterReadingSuggestionIssue.LowerThanPrevious,
            PreviousValue = 1500
        }, suggestion);
    }

    [Fact]
    public async Task Recognize_NothingRead_Returns200WithoutAValue()
    {
        var suggestion = await RecognizeOkAsync();

        Assert.Equal(new RecognizeUtilityReadingResponse
        {
            ServiceId = _electricityId,
            Issue = MeterReadingSuggestionIssue.Unreadable
        }, suggestion);
    }

    [Fact]
    public async Task Recognize_ServiceIsNotAMeterOfTheRoom_Returns400()
    {
        var internetId = await CreateServiceAsync("Internet", UtilityBillingMethod.Fixed);

        var response = await RecognizeAsync(serviceId: internetId);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("serviceId", await response.Content.ReadAsStringAsync());
        Assert.Equal(0, factory.MeterReadings.Calls);
    }

    [Fact]
    public async Task Recognize_FileOrServiceMissing_Returns400()
    {
        var withoutFile = FrameContent();
        withoutFile.Add(new StringContent(_electricityId.ToString()), "serviceId");
        var withoutService = FrameContent();
        withoutService.Add(ImageContent("image/png"), "file", "meter.png");

        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsync(Url(_roomId), withoutFile)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsync(Url(_roomId), withoutService)).StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("0")]
    [InlineData("0.2")]
    public async Task Recognize_FrameMissingOrInvalid_Returns400(string? frameWidth)
    {
        var response = await RecognizeAsync(frameWidth: frameWidth);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("frameWidth", await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, factory.MeterReadings.Calls);
    }

    [Fact]
    public async Task Recognize_NotAnImage_Returns400()
    {
        var response = await RecognizeAsync(contentType: "application/pdf");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Recognize_RoomOfAnotherOrganization_Returns404()
    {
        var (otherClient, _) = await factory.CreateOtherOrganizationMemberClientAsync();

        var response = await RecognizeAsync(client: otherClient);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(0, factory.MeterReadings.Calls);
    }

    [Fact]
    public async Task Recognize_OverLimit_Returns429WithoutReadingThePhoto()
    {
        for (var i = 0; i < MeterReadingRecognitionService.RecognitionLimit; i++)
        {
            await RecognizeOkAsync();
        }

        var response = await RecognizeAsync();

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.NotNull(response.Headers.RetryAfter);
        Assert.Equal(MeterReadingRecognitionService.RecognitionLimit, factory.MeterReadings.Calls);
    }

    private static string Url(Guid roomId) => $"/api/rooms/{roomId}/utility-readings/recognize";

    private static ByteArrayContent ImageContent(string contentType)
    {
        var content = new ByteArrayContent(PngBytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return content;
    }

    private Task<HttpResponseMessage> RecognizeAsync(
        Guid? serviceId = null, string contentType = "image/png", HttpClient? client = null, string? frameWidth = "383")
    {
        var content = FrameContent(frameWidth);
        content.Add(new StringContent((serviceId ?? _electricityId).ToString()), "serviceId");
        content.Add(ImageContent(contentType), "file", "meter.png");
        return (client ?? _client).PostAsync(Url(_roomId), content);
    }

    private static MultipartFormDataContent FrameContent(string? width = "383")
    {
        var content = new MultipartFormDataContent
        {
            { new StringContent("785"), "frameX" },
            { new StringContent("960"), "frameY" },
            { new StringContent("76"), "frameHeight" }
        };
        if (width is not null)
        {
            content.Add(new StringContent(width), "frameWidth");
        }

        return content;
    }

    private async Task<RecognizeUtilityReadingResponse> RecognizeOkAsync()
    {
        var response = await RecognizeAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ApiResponse<RecognizeUtilityReadingResponse>>(JsonOptions))!.Data!;
    }

    private async Task<Guid> CreateServiceAsync(string name, UtilityBillingMethod billingMethod)
    {
        var response = await _client.PostAsJsonAsync("/api/utility-services", new CreateUtilityServiceRequest
        {
            PropertyId = _propertyId,
            Name = name,
            Type = UtilityType.Other,
            BillingMethod = billingMethod,
            Unit = "kWh",
            DefaultUnitPrice = 3500,
            IsActive = true
        }, JsonOptions);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ApiResponse<UtilityServiceResponse>>(JsonOptions))!.Data!.Id;
    }

    private async Task RecordAsync(decimal currentValue)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var response = await _client.PostAsJsonAsync($"/api/rooms/{_roomId}/utility-readings", new RecordRoomUtilityReadingsRequest
        {
            Type = UtilityReadingType.Periodic,
            ReadingMonth = BillingMonth.Of(today).FirstDay,
            ReadOn = today,
            Items = [new RecordRoomUtilityReadingItemRequest { ServiceId = _electricityId, CurrentValue = currentValue, PreviousValue = 0 }]
        }, JsonOptions);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }
}
