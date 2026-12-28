using System.Net;
using System.Net.Http.Json;
using BoardingHouse.Application.DTOs.Organizations;
using BoardingHouse.Application.DTOs.Properties;
using BoardingHouse.Application.DTOs.Rooms;

namespace BoardingHouse.IntegrationTests.Fixtures;

// Creates data through the API; the client must be allowed to
internal static class TestApi
{
    public static async Task<Guid> CreateOrganizationAsync(this HttpClient client, string name, Guid ownerId)
    {
        var response = await client.PostAsJsonAsync(
            "/api/organizations", new CreateOrganizationRequest { Name = name, OwnerId = ownerId });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await TestJson.ReadDataAsync<OrganizationResponse>(response)).Id;
    }

    public static async Task<Guid> CreatePropertyAsync(this HttpClient client, Guid organizationId, string name)
    {
        var response = await client.PostAsJsonAsync(
            "/api/properties", new CreatePropertyRequest { OrganizationId = organizationId, Name = name });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await TestJson.ReadDataAsync<PropertyResponse>(response)).Id;
    }

    public static async Task<Guid> CreateRoomAsync(
        this HttpClient client,
        Guid propertyId,
        string roomNumber,
        decimal? monthlyRent = 3_000_000,
        decimal? depositAmount = 2_000_000,
        int? capacity = 3)
    {
        var response = await client.PostAsJsonAsync("/api/rooms", new CreateRoomRequest
        {
            PropertyId = propertyId,
            RoomNumber = roomNumber,
            MonthlyRent = monthlyRent,
            DepositAmount = depositAmount,
            Capacity = capacity
        }, TestJson.JsonOptions);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await TestJson.ReadDataAsync<RoomResponse>(response)).Id;
    }
}
