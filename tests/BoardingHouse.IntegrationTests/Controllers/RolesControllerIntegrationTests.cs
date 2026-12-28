using System.Net;
using System.Net.Http.Json;
using BoardingHouse.Api.Common;
using BoardingHouse.IntegrationTests.Fixtures;
using BoardingHouse.Application.DTOs.Roles;

namespace BoardingHouse.IntegrationTests.Controllers;

public class RolesControllerIntegrationTests(PostgresApiFactory factory)
    : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private readonly HttpClient _client = factory.CreateClient();

    public async Task InitializeAsync()
    {
        await factory.ResetAsync();
        await factory.LoginAsPlatformAdminAsync(_client);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task GetAll_AuthenticatedWithPermission_ReturnsSeededRoles()
    {
        var response = await _client.GetAsync("/api/roles");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<ApiResponse<List<RoleResponse>>>())?.Data;
        Assert.NotNull(body);
        Assert.Contains(body!, r => r.Slug == "platform_admin");
        Assert.Contains(body!, r => r.Slug == "platform_staff");
    }

    [Fact]
    public async Task GetAll_WithoutAuthentication_Returns401()
    {
        using var unauthenticatedClient = factory.CreateClient();

        var response = await unauthenticatedClient.GetAsync("/api/roles");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task GetAll_AuthenticatedWithoutRoleReadPermission_Returns403()
    {
        var (unprivilegedClient, _) = await factory.RegisterAndLoginAsync("No Permission User");

        var response = await unprivilegedClient.GetAsync("/api/roles");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
