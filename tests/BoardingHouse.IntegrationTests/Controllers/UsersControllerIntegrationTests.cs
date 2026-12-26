using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BoardingHouse.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BoardingHouse.Api.Common;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Media;
using BoardingHouse.Domain.Organizations;
using BoardingHouse.Application.DTOs.Auth;
using BoardingHouse.Application.DTOs.Leases;
using BoardingHouse.Application.DTOs.Users;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.Services.EmailVerification;
using static BoardingHouse.IntegrationTests.Fixtures.TestJson;

namespace BoardingHouse.IntegrationTests.Controllers;

public class UsersControllerIntegrationTests(PostgresApiFactory factory)
    : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private readonly HttpClient _client = factory.CreateClient();

    private static readonly byte[] PngBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52];

    private Guid _actorId;

    public async Task InitializeAsync()
    {
        await factory.ResetAsync();
        _actorId = await factory.LoginAsPlatformAdminAsync(_client);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private static CreateUserRequest ValidCreateRequest(string email = "user@test.com") => new()
    {
        Email = email,
        Phone = "0900000000",
        Password = "password123",
        PasswordConfirmation = "password123",
        FullName = "Test User"
    };

    [Fact]
    public async Task Create_ValidRequest_Returns201WithLocationAndBody()
    {
        var response = await _client.PostAsJsonAsync("/api/users", ValidCreateRequest());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(response.Headers.Location);

        var body = (await response.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())?.Data;
        Assert.NotNull(body);
        Assert.Equal("user@test.com", body!.Email);
        Assert.True(body.IsActive);
    }

    [Fact]
    public async Task Create_WithEmail_SendsConfirmationLink_AndUserCanLogInAtOnce()
    {
        var created = await CreateUserAsync(ValidCreateRequest());

        Assert.Null(created.EmailVerifiedAt);
        Assert.False(created.AwaitingEmailVerification);
        await factory.RunBackgroundJobsAsync();
        var mail = Assert.Single(factory.Email.Sent);
        Assert.Equal("user@test.com", mail.To);
        Assert.Equal(EmailVerificationTemplates.ConfirmationSubject, mail.Subject);

        var login = await factory.CreateClient().PostAsJsonAsync("/api/auth/login",
            new LoginRequest { Identifier = "user@test.com", Password = "password123" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        var verify = await _client.PostAsJsonAsync("/api/auth/verify-email",
            new VerifyEmailRequest { Token = EmailVerificationApiFactory.TokenIn(mail) });
        Assert.Equal(HttpStatusCode.NoContent, verify.StatusCode);

        var user = (await (await _client.GetAsync($"/api/users/{created.Id}")).Content
            .ReadFromJsonAsync<ApiResponse<UserResponse>>())!.Data!;
        Assert.NotNull(user.EmailVerifiedAt);
    }

    [Fact]
    public async Task Create_WithoutEmail_SendsNothing()
    {
        await CreateUserAsync(ValidCreateRequest() with { Email = null });
        await factory.RunBackgroundJobsAsync();

        Assert.Empty(factory.Email.Sent);
    }

    [Fact]
    public async Task Create_WithPlatformRole_PersistsRoleAndReturnsIt()
    {
        var roleId = await GetRoleIdAsync(RoleSlugs.PlatformStaff);

        var response = await _client.PostAsJsonAsync("/api/users", ValidCreateRequest() with { PlatformRoleId = roleId });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())?.Data;
        Assert.Equal(RoleSlugs.PlatformStaff, body!.PlatformRole?.Slug);

        var fetched = (await _client.GetFromJsonAsync<ApiResponse<UserResponse>>($"/api/users/{body.Id}"))?.Data;
        Assert.Equal(RoleSlugs.PlatformStaff, fetched!.PlatformRole?.Slug);
    }

    [Fact]
    public async Task GetAll_ReturnsTenantOrganizations_IgnoringDraftLeases()
    {
        var tenant = await CreateUserAsync(ValidCreateRequest("tenant@test.com"));
        var activeRoomId = await CreateRoomAsync(await CreateOrganizationAsync("Alpha"));
        var draftRoomId = await CreateRoomAsync(await CreateOrganizationAsync("Beta"));
        var activeLeaseId = await CreateLeaseAsync(activeRoomId, tenant.Id);
        await CreateLeaseAsync(draftRoomId, tenant.Id);

        var activate = await _client.PostAsync($"/api/leases/{activeLeaseId}/activate", null);
        Assert.Equal(HttpStatusCode.OK, activate.StatusCode);

        var body = (await _client.GetFromJsonAsync<ApiResponse<PagedResult<UserResponse>>>("/api/users"))?.Data;
        var listed = body!.Items.Single(u => u.Id == tenant.Id);
        var organization = Assert.Single(listed.TenantOrganizations);
        Assert.Equal("Alpha", organization.OrganizationName);
        Assert.True(organization.HasActiveLease);
        Assert.Empty(body.Items.Single(u => u.Id == _actorId).TenantOrganizations);
    }

    [Fact]
    public async Task GetAll_TenantOfDeletedOrganization_HidesThatOrganization()
    {
        var tenant = await CreateUserAsync(ValidCreateRequest("tenant@test.com"));
        var organizationId = await CreateOrganizationAsync("Gone");
        var leaseId = await CreateLeaseAsync(await CreateRoomAsync(organizationId), tenant.Id);
        var activate = await _client.PostAsync($"/api/leases/{leaseId}/activate", null);
        Assert.Equal(HttpStatusCode.OK, activate.StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await context.Organizations
                .Where(o => o.Id == organizationId)
                .ExecuteUpdateAsync(s => s.SetProperty(o => o.DeletedAt, DateTimeOffset.UtcNow));
        }

        var body = (await _client.GetFromJsonAsync<ApiResponse<PagedResult<UserResponse>>>("/api/users"))?.Data;
        Assert.Empty(body!.Items.Single(u => u.Id == tenant.Id).TenantOrganizations);
    }

    private async Task<UserResponse> CreateUserAsync(CreateUserRequest request)
    {
        var response = await _client.PostAsJsonAsync("/api/users", request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())!.Data!;
    }

    private async Task<Guid> CreateOrganizationAsync(string name)
    {
        var organization = TestEntities.New<Organization>(new { Name = name, CreatedBy = SentinelActors.System });
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        context.Organizations.Add(organization);
        await context.SaveChangesAsync();
        return organization.Id;
    }

    private async Task<Guid> CreateRoomAsync(Guid organizationId)
    {
        var propertyId = await _client.CreatePropertyAsync(organizationId, $"Property {Guid.NewGuid():N}");
        return await _client.CreateRoomAsync(propertyId, "101");
    }

    private async Task<Guid> CreateLeaseAsync(Guid roomId, Guid tenantUserId)
    {
        var response = await _client.PostAsJsonAsync("/api/leases", new CreateLeaseRequest
        {
            RoomId = roomId,
            StartDate = new DateOnly(2026, 11, 1),
            Tenants = [new CreateLeaseTenantRequest { UserId = tenantUserId, IsRepresentative = true }]
        }, JsonOptions);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ApiResponse<LeaseResponse>>(JsonOptions))!.Data!.Id;
    }

    [Fact]
    public async Task GetAll_ReturnsPlatformRole()
    {
        var response = await _client.GetAsync("/api/users");

        var body = (await response.Content.ReadFromJsonAsync<ApiResponse<PagedResult<UserResponse>>>())?.Data;
        var actor = Assert.Single(body!.Items);
        Assert.Equal(RoleSlugs.PlatformAdmin, actor.PlatformRole?.Slug);
    }

    [Fact]
    public async Task Update_ReturnsPlatformRole()
    {
        var response = await _client.PatchAsJsonAsync($"/api/users/{_actorId}", new { fullName = "Renamed Actor" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())?.Data;
        Assert.Equal("Renamed Actor", body!.FullName);
        Assert.Equal(RoleSlugs.PlatformAdmin, body.PlatformRole?.Slug);
    }

    [Fact]
    public async Task Create_WithOrganizationRole_Returns400()
    {
        var roleId = await GetRoleIdAsync(RoleSlugs.OrganizationStaff);

        var response = await _client.PostAsJsonAsync("/api/users", ValidCreateRequest() with { PlatformRoleId = roleId });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Create_WithInactivePlatformRole_Returns400()
    {
        var role = TestEntities.New<Role>(new { Name = "Retired", Slug = "retired", Scope = RoleScope.Platform, IsActive = false, CreatedBy = SentinelActors.System });
        using (var scope = factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            context.Roles.Add(role);
            await context.SaveChangesAsync();
        }

        var response = await _client.PostAsJsonAsync("/api/users", ValidCreateRequest() with { PlatformRoleId = role.Id });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private async Task<Guid> GetRoleIdAsync(string slug)
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await context.Roles.Where(r => r.Slug == slug).Select(r => r.Id).SingleAsync();
    }

    [Fact]
    public async Task Create_DuplicateEmail_Returns409()
    {
        await _client.PostAsJsonAsync("/api/users", ValidCreateRequest());

        var response = await _client.PostAsJsonAsync("/api/users", ValidCreateRequest());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Create_InvalidPayload_Returns400()
    {
        var response = await _client.PostAsJsonAsync("/api/users", new CreateUserRequest
        {
            Email = "not-an-email",
            Password = "123",
            PasswordConfirmation = "456",
            FullName = ""
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task GetById_UnknownId_Returns404()
    {
        var response = await _client.GetAsync($"/api/users/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetAll_NoOtherUsers_ReturnsOnlyAuthenticatedActor()
    {
        var response = await _client.GetAsync("/api/users");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<ApiResponse<PagedResult<UserResponse>>>())?.Data;
        Assert.NotNull(body);
        Assert.Single(body!.Items);
        Assert.Equal(TestAuth.AdminEmail, body.Items[0].Email);
    }

    [Fact]
    public async Task GetAll_ExistingUsers_ReturnsAllExcludingDeleted()
    {
        var createResponse = await _client.PostAsJsonAsync("/api/users", ValidCreateRequest("keep@test.com") with { Phone = "0911111111" });
        var kept = (await createResponse.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())?.Data;

        var toDeleteResponse = await _client.PostAsJsonAsync("/api/users", ValidCreateRequest("delete@test.com") with { Phone = "0922222222" });
        var toDelete = (await toDeleteResponse.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())?.Data;
        await _client.DeleteAsync($"/api/users/{toDelete!.Id}");

        var response = await _client.GetAsync("/api/users");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<ApiResponse<PagedResult<UserResponse>>>())?.Data;
        Assert.NotNull(body);
        Assert.Contains(body!.Items, u => u.Id == kept!.Id);
        Assert.DoesNotContain(body.Items, u => u.Id == toDelete.Id);
    }

    [Fact]
    public async Task GetAll_MultiplePages_ReturnsCorrectPageAndMetadata()
    {
        for (var i = 0; i < 25; i++)
        {
            await _client.PostAsJsonAsync("/api/users", ValidCreateRequest($"user{i}@test.com") with { Phone = $"09{i:D8}" });
        }

        var page1Response = await _client.GetAsync("/api/users?page=1&pageSize=10");
        var page1 = (await page1Response.Content.ReadFromJsonAsync<ApiResponse<PagedResult<UserResponse>>>())?.Data;
        Assert.Equal(10, page1!.Items.Count);
        Assert.Equal(26, page1.TotalItems); // 25 + actor
        Assert.Equal(3, page1.TotalPages);

        var page3Response = await _client.GetAsync("/api/users?page=3&pageSize=10");
        var page3 = (await page3Response.Content.ReadFromJsonAsync<ApiResponse<PagedResult<UserResponse>>>())?.Data;
        Assert.Equal(6, page3!.Items.Count);

        var page99Response = await _client.GetAsync("/api/users?page=99&pageSize=10");
        var page99 = (await page99Response.Content.ReadFromJsonAsync<ApiResponse<PagedResult<UserResponse>>>())?.Data;
        Assert.Empty(page99!.Items);
    }

    [Fact]
    public async Task GetAll_SearchByEmailOrFullName_ReturnsMatchingItemsOnly()
    {
        await _client.PostAsJsonAsync("/api/users", ValidCreateRequest("coffee.lover@test.com") with { Phone = "0911111112" });
        await _client.PostAsJsonAsync("/api/users", ValidCreateRequest("tea.lover@test.com") with { Phone = "0911111113" });

        var response = await _client.GetAsync("/api/users?search=coffee");
        var result = (await response.Content.ReadFromJsonAsync<ApiResponse<PagedResult<UserResponse>>>())?.Data;

        Assert.Single(result!.Items);
        Assert.Equal("coffee.lover@test.com", result.Items[0].Email);
    }

    [Theory]
    [InlineData("0912345")]
    [InlineData("+84 912.345")]
    [InlineData("12345678")]
    public async Task GetAll_SearchByPhone_MatchesNormalizedPhone(string search)
    {
        await _client.PostAsJsonAsync("/api/users", ValidCreateRequest("phone.match@test.com") with { Phone = "0912345678" });
        await _client.PostAsJsonAsync("/api/users", ValidCreateRequest("phone.other@test.com") with { Phone = "0987654321" });

        var result = (await _client.GetFromJsonAsync<ApiResponse<PagedResult<UserResponse>>>(
            $"/api/users?search={Uri.EscapeDataString(search)}"))?.Data;

        var user = Assert.Single(result!.Items);
        Assert.Equal("phone.match@test.com", user.Email);
    }

    [Theory]
    [InlineData("+84")]
    [InlineData("+84 ")]
    [InlineData("+84 9")]
    public async Task GetAll_SearchByCountryPrefixOnly_DoesNotMatchEveryPhone(string search)
    {
        await _client.PostAsJsonAsync("/api/users", ValidCreateRequest("phone.match@test.com") with { Phone = "0912345678" });

        var result = (await _client.GetFromJsonAsync<ApiResponse<PagedResult<UserResponse>>>(
            $"/api/users?search={Uri.EscapeDataString(search)}"))?.Data;

        Assert.Empty(result!.Items);
    }

    [Fact]
    public async Task GetAll_SearchByFullName_IsCaseInsensitive()
    {
        await _client.PostAsJsonAsync("/api/users", ValidCreateRequest("named@test.com") with { Phone = "0911111115", FullName = "Nguyen Van Binh" });

        var result = (await _client.GetFromJsonAsync<ApiResponse<PagedResult<UserResponse>>>("/api/users?search=van%20BINH"))?.Data;

        var user = Assert.Single(result!.Items);
        Assert.Equal("named@test.com", user.Email);
    }

    [Fact]
    public async Task GetAll_FilterByIsActive_ReturnsMatchingItemsOnly()
    {
        var inactiveResponse = await _client.PostAsJsonAsync("/api/users", ValidCreateRequest("inactive@test.com") with { Phone = "0911111114" });
        var inactive = (await inactiveResponse.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())?.Data;
        await _client.PatchAsJsonAsync($"/api/users/{inactive!.Id}", new UpdateUserRequest { IsActive = false });

        var filteredResponse = await _client.GetAsync("/api/users?isActive=false");
        var filtered = (await filteredResponse.Content.ReadFromJsonAsync<ApiResponse<PagedResult<UserResponse>>>())?.Data;
        Assert.All(filtered!.Items, u => Assert.False(u.IsActive));
        Assert.Contains(filtered.Items, u => u.Id == inactive.Id);

        var allResponse = await _client.GetAsync("/api/users");
        var all = (await allResponse.Content.ReadFromJsonAsync<ApiResponse<PagedResult<UserResponse>>>())?.Data;
        Assert.Contains(all!.Items, u => u.Id == inactive.Id);
        Assert.True(all.Items.Count > filtered.Items.Count);
    }

    [Fact]
    public async Task GetAll_SortByEmailDescending_ReturnsInDescendingOrder()
    {
        await _client.PostAsJsonAsync("/api/users", ValidCreateRequest("alpha@test.com") with { Phone = "0911111115" });
        await _client.PostAsJsonAsync("/api/users", ValidCreateRequest("zeta@test.com") with { Phone = "0911111116" });

        var response = await _client.GetAsync("/api/users?sortBy=email&sortOrder=desc");
        var result = (await response.Content.ReadFromJsonAsync<ApiResponse<PagedResult<UserResponse>>>())?.Data;

        var emails = result!.Items.Select(u => u.Email).ToList();
        Assert.Equal(emails.OrderByDescending(e => e), emails);
    }

    [Fact]
    public async Task GetAll_SortByEmailAscending_ReturnsInAscendingOrder()
    {
        await _client.PostAsJsonAsync("/api/users", ValidCreateRequest("alpha@test.com") with { Phone = "0911111115" });
        await _client.PostAsJsonAsync("/api/users", ValidCreateRequest("zeta@test.com") with { Phone = "0911111116" });

        var response = await _client.GetAsync("/api/users?sortBy=email&sortOrder=asc");
        var result = (await response.Content.ReadFromJsonAsync<ApiResponse<PagedResult<UserResponse>>>())?.Data;

        var emails = result!.Items.Select(u => u.Email).ToList();
        Assert.Equal(emails.OrderBy(e => e), emails);
    }

    [Fact]
    public async Task GetAll_SortByUnknownField_FallsBackToDefaultWithoutError()
    {
        var response = await _client.GetAsync("/api/users?sortBy=unknown-field");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task GetAll_NoSortOrderProvided_DefaultsToDescendingByCreatedAt()
    {
        await _client.PostAsJsonAsync("/api/users", ValidCreateRequest("second@test.com") with { Phone = "0911111121" });

        var response = await _client.GetAsync("/api/users");
        var result = (await response.Content.ReadFromJsonAsync<ApiResponse<PagedResult<UserResponse>>>())?.Data;

        Assert.Equal("second@test.com", result!.Items[0].Email);
    }

    [Fact]
    public async Task GetAll_SortOrderInvalidValue_Returns400()
    {
        var response = await _client.GetAsync("/api/users?sortOrder=invalid");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task GetAll_PageBeyondIntOverflowThreshold_ReturnsEmptyWithoutError()
    {
        // (page - 1) * pageSize must not overflow Int32 and wrap into a negative SQL OFFSET.
        var response = await _client.GetAsync("/api/users?page=21474838&pageSize=100");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = (await response.Content.ReadFromJsonAsync<ApiResponse<PagedResult<UserResponse>>>())?.Data;
        Assert.Empty(result!.Items);
    }

    [Fact]
    public async Task GetAll_SearchContainingLikeWildcards_MatchesLiterally()
    {
        await _client.PostAsJsonAsync("/api/users", ValidCreateRequest("john_doe@test.com") with { Phone = "0911111117" });
        await _client.PostAsJsonAsync("/api/users", ValidCreateRequest("johnxdoe@test.com") with { Phone = "0911111118" });

        var response = await _client.GetAsync("/api/users?search=john_doe");
        var result = (await response.Content.ReadFromJsonAsync<ApiResponse<PagedResult<UserResponse>>>())?.Data;

        Assert.Single(result!.Items);
        Assert.Equal("john_doe@test.com", result.Items[0].Email);
    }

    [Fact]
    public async Task GetAll_TiedSortValues_PaginatesWithoutDuplicatesAcrossPages()
    {
        for (var i = 0; i < 15; i++)
        {
            await _client.PostAsJsonAsync("/api/users", ValidCreateRequest($"tied{i}@test.com") with { Phone = $"0922{i:D6}" });
        }

        var page1Response = await _client.GetAsync("/api/users?page=1&pageSize=10&sortBy=isActive");
        var page1 = (await page1Response.Content.ReadFromJsonAsync<ApiResponse<PagedResult<UserResponse>>>())?.Data;

        var page2Response = await _client.GetAsync("/api/users?page=2&pageSize=10&sortBy=isActive");
        var page2 = (await page2Response.Content.ReadFromJsonAsync<ApiResponse<PagedResult<UserResponse>>>())?.Data;

        var page1Ids = page1!.Items.Select(u => u.Id);
        var page2Ids = page2!.Items.Select(u => u.Id);

        Assert.Empty(page1Ids.Intersect(page2Ids));
    }

    [Fact]
    public async Task Update_UnknownId_Returns404()
    {
        var response = await _client.PatchAsJsonAsync($"/api/users/{Guid.NewGuid()}", new UpdateUserRequest
        {
            Phone = "0900000000",
            FullName = "Test User",
            IsActive = true
        });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Update_IsActiveWrongType_Returns400()
    {
        var createResponse = await _client.PostAsJsonAsync("/api/users", ValidCreateRequest());
        var created = (await createResponse.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())?.Data;

        var content = new StringContent("{\"isActive\":\"test\"}", System.Text.Encoding.UTF8, "application/json");
        var response = await _client.PatchAsync($"/api/users/{created!.Id}", content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Update_EmptyBody_KeepsFieldsUnchanged()
    {
        var createResponse = await _client.PostAsJsonAsync("/api/users", ValidCreateRequest());
        var created = (await createResponse.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())?.Data;

        var response = await _client.PatchAsJsonAsync($"/api/users/{created!.Id}", new UpdateUserRequest());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = (await response.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())?.Data;
        Assert.Equal(created.Email, updated!.Email);
    }

    [Fact]
    public async Task Update_EmailField_UpdatesEmail()
    {
        var createResponse = await _client.PostAsJsonAsync("/api/users", ValidCreateRequest());
        var created = (await createResponse.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())?.Data;

        var response = await _client.PatchAsJsonAsync($"/api/users/{created!.Id}", new UpdateUserRequest { Email = "changed@test.com" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = (await response.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())?.Data;
        Assert.Equal("changed@test.com", updated!.Email);
    }

    [Fact]
    public async Task Update_EmailOfAVerifiedUser_DropsTheVerificationAndMailsTheNewAddress()
    {
        using (var scope = factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var actor = await context.Users.SingleAsync(u => u.Id == _actorId);
            actor.VerifyEmail(DateTimeOffset.UtcNow);
            await context.SaveChangesAsync();
        }

        var response = await _client.PatchAsJsonAsync($"/api/users/{_actorId}", new UpdateUserRequest { Email = "changed@test.com" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = (await response.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())?.Data;
        Assert.Equal("changed@test.com", updated!.Email);
        Assert.Null(updated.EmailVerifiedAt);
        await factory.RunBackgroundJobsAsync();
        var mail = Assert.Single(factory.Email.Sent, m => m.To == "changed@test.com");
        Assert.Equal(EmailVerificationTemplates.ConfirmationSubject, mail.Subject);
    }

    [Fact]
    public async Task Update_EmailAlreadyUsedByAnotherUser_Returns409()
    {
        var firstResponse = await _client.PostAsJsonAsync("/api/users", ValidCreateRequest("first@test.com") with { Phone = "0911111117" });
        var first = (await firstResponse.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())?.Data;

        var secondResponse = await _client.PostAsJsonAsync("/api/users", ValidCreateRequest("second@test.com") with { Phone = "0911111118" });
        var second = (await secondResponse.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())?.Data;

        var response = await _client.PatchAsJsonAsync($"/api/users/{second!.Id}", new UpdateUserRequest { Email = first!.Email });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Update_SameEmailAsCurrent_Returns200()
    {
        var createResponse = await _client.PostAsJsonAsync("/api/users", ValidCreateRequest());
        var created = (await createResponse.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())?.Data;

        var response = await _client.PatchAsJsonAsync($"/api/users/{created!.Id}", new UpdateUserRequest { Email = created.Email, FullName = "Updated Name" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = (await response.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())?.Data;
        Assert.Equal(created.Email, updated!.Email);
        Assert.Equal("Updated Name", updated.FullName);
    }

    [Fact]
    public async Task Update_PhoneAlreadyUsedByAnotherUser_Returns409()
    {
        var firstResponse = await _client.PostAsJsonAsync("/api/users", ValidCreateRequest("first2@test.com") with { Phone = "0911111119" });
        var first = (await firstResponse.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())?.Data;

        var secondResponse = await _client.PostAsJsonAsync("/api/users", ValidCreateRequest("second2@test.com") with { Phone = "0911111120" });
        var second = (await secondResponse.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())?.Data;

        var response = await _client.PatchAsJsonAsync($"/api/users/{second!.Id}", new UpdateUserRequest { Phone = first!.Phone });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Update_SamePhoneAsCurrent_Returns200()
    {
        var createResponse = await _client.PostAsJsonAsync("/api/users", ValidCreateRequest());
        var created = (await createResponse.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())?.Data;

        var response = await _client.PatchAsJsonAsync($"/api/users/{created!.Id}", new UpdateUserRequest { Phone = created.Phone, FullName = "Updated Name" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = (await response.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())?.Data;
        Assert.Equal(created.Phone, updated!.Phone);
        Assert.Equal("Updated Name", updated.FullName);
    }

    [Fact]
    public async Task Update_OnlyOneField_KeepsOtherFieldsUnchanged()
    {
        var createResponse = await _client.PostAsJsonAsync("/api/users", ValidCreateRequest());
        var created = (await createResponse.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())?.Data;

        var response = await _client.PatchAsJsonAsync($"/api/users/{created!.Id}", new UpdateUserRequest { FullName = "Only Name Changed" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = (await response.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())?.Data;
        Assert.Equal("Only Name Changed", updated!.FullName);
        Assert.Equal(created.Email, updated.Email);
        Assert.Equal(created.Phone, updated.Phone);
        Assert.Equal(created.IsActive, updated.IsActive);
    }

    [Fact]
    public async Task Delete_UnknownId_Returns404()
    {
        var response = await _client.DeleteAsync($"/api/users/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task DeleteOrDeactivate_OwnAccount_Returns409()
    {
        var delete = await _client.DeleteAsync($"/api/users/{_actorId}");
        var deactivate = await _client.PatchAsJsonAsync($"/api/users/{_actorId}", new { isActive = false });

        Assert.Equal(HttpStatusCode.Conflict, delete.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, deactivate.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Deactivate_EndsTheSessionsForGood_EvenAfterReactivation()
    {
        var user = await CreateUserAsync(ValidCreateRequest());
        var client = factory.CreateClient();
        var login = await client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest { Identifier = user.Email!, Password = "password123" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        foreach (var isActive in new[] { false, true })
        {
            var update = await _client.PatchAsJsonAsync($"/api/users/{user.Id}", new { isActive });
            Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        }

        var refresh = await client.PostAsync("/api/auth/refresh-token", null);

        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
        using var scope = factory.Services.CreateScope();
        var token = await scope.ServiceProvider.GetRequiredService<AppDbContext>().RefreshTokens.SingleAsync(t => t.UserId == user.Id);
        Assert.Equal(RevokedReason.AccountDeactivated, token.RevokedReason);
    }

    [Fact]
    public async Task Delete_OrganizationOwner_Returns409()
    {
        var owner = await CreateUserAsync(ValidCreateRequest("owner@test.com"));
        var organization = await _client.PostAsJsonAsync("/api/organizations", new { name = "Owned", ownerId = owner.Id });
        Assert.Equal(HttpStatusCode.Created, organization.StatusCode);

        var response = await _client.DeleteAsync($"/api/users/{owner.Id}");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Delete_TenantOfOpenLease_Returns409UntilTheLeaseIsGone()
    {
        var tenant = await CreateUserAsync(ValidCreateRequest("tenant@test.com"));
        var leaseId = await CreateLeaseAsync(await CreateRoomAsync(await CreateOrganizationAsync("Alpha")), tenant.Id);

        Assert.Equal(HttpStatusCode.Conflict, (await _client.DeleteAsync($"/api/users/{tenant.Id}")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"/api/leases/{leaseId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"/api/users/{tenant.Id}")).StatusCode);
    }

    private async Task<HttpClient> CreateClientOfSecondAdminAsync()
    {
        var admin = await CreateUserAsync(ValidCreateRequest("admin-2@test.com") with
        {
            PlatformRoleId = await GetRoleIdAsync(RoleSlugs.PlatformAdmin)
        });
        var client = factory.CreateClient();
        await client.LoginAsync(admin.Email!);
        return client;
    }

    [Fact]
    public async Task Delete_UserWithTenantProfile_SoftDeletesProfileAndFreesIdentityNumber()
    {
        var created = (await (await _client.PostAsJsonAsync("/api/users", ValidCreateRequest()))
            .Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())!.Data!;

        using (var scope = factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            context.TenantProfiles.Add(TenantProfile.Create(
                created.Id,
                TenantProfileDetails.Empty with
                {
                    IdentityType = IdentityType.CitizenIdentityCard,
                    IdentityNumber = "001095012345"
                },
                _actorId));
            await context.SaveChangesAsync();
        }

        var response = await _client.DeleteAsync($"/api/users/{created.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var profile = await context.TenantProfiles.IgnoreQueryFilters().SingleAsync(t => t.UserId == created.Id);
            Assert.NotNull(profile.DeletedAt);

            context.TenantProfiles.Add(TenantProfile.Create(
                _actorId,
                TenantProfileDetails.Empty with
                {
                    IdentityType = IdentityType.CitizenIdentityCard,
                    IdentityNumber = "001095012345"
                },
                _actorId));
            await context.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task FullLifecycle_CreateUpdateDelete_BehavesCorrectly()
    {
        var createResponse = await _client.PostAsJsonAsync("/api/users", ValidCreateRequest());
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        var created = (await createResponse.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())?.Data;

        var updateResponse = await _client.PatchAsJsonAsync($"/api/users/{created!.Id}", new UpdateUserRequest
        {
            Phone = "0911111111",
            FullName = "Updated Name",
            IsActive = false
        });
        Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);
        var updated = (await updateResponse.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())?.Data;

        Assert.Equal("Updated Name", updated!.FullName);
        Assert.Equal("0911111111", updated.Phone);
        Assert.False(updated.IsActive);

        var deleteResponse = await _client.DeleteAsync($"/api/users/{created.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);

        var getAfterDeleteResponse = await _client.GetAsync($"/api/users/{created.Id}");
        Assert.Equal(HttpStatusCode.NotFound, getAfterDeleteResponse.StatusCode);
    }

    [Fact]
    public async Task GetAll_WithoutAuthentication_Returns401()
    {
        using var unauthenticatedClient = factory.CreateClient();

        var response = await unauthenticatedClient.GetAsync("/api/users");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private async Task<UserResponse> UpdateActorAvatarAsync()
    {
        var file = new ByteArrayContent(PngBytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        var response = await _client.PutAsync("/api/auth/me/avatar", new MultipartFormDataContent { { file, "file", "me.png" } });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())!.Data!;
    }

    private async Task<List<MediaAsset>> GetAvatarRowsAsync(Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await context.MediaAssets
            .IgnoreQueryFilters()
            .Where(m => m.EntityType == MediaAssetEntityType.UserAvatar && m.EntityId == userId)
            .OrderBy(m => m.CreatedAt)
            .ToListAsync();
    }

    [Theory]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task AvatarEndpoint_ByUserId_IsNotExposed(string method)
    {
        var response = await _client.SendAsync(new HttpRequestMessage(new HttpMethod(method), $"/api/users/{_actorId}/avatar"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Delete_UserWithAvatar_KeepsAvatarAndItsFileForRestore()
    {
        await UpdateActorAvatarAsync();
        var otherAdmin = await CreateClientOfSecondAdminAsync();

        var response = await otherAdmin.DeleteAsync($"/api/users/{_actorId}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var row = Assert.Single(await GetAvatarRowsAsync(_actorId));
        Assert.Null(row.DeletedAt);
        Assert.Single(factory.Storage.Files);
    }

    [Fact]
    public async Task Update_KeepsAvatar()
    {
        var withAvatar = await UpdateActorAvatarAsync();

        var response = await _client.PatchAsJsonAsync($"/api/users/{_actorId}", new UpdateUserRequest { FullName = "Renamed" });

        var updated = (await response.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())!.Data!;
        Assert.Equal("Renamed", updated.FullName);
        Assert.Equal(withAvatar.AvatarUrl, updated.AvatarUrl);
    }

    [Fact]
    public async Task Reads_ReturnAvatarUrl()
    {
        var updated = await UpdateActorAvatarAsync();
        Assert.NotNull(updated.AvatarUrl);

        var byId = (await _client.GetFromJsonAsync<ApiResponse<UserResponse>>($"/api/users/{_actorId}"))!.Data!;
        var list = (await _client.GetFromJsonAsync<ApiResponse<PagedResult<UserResponse>>>("/api/users"))!.Data!;
        var me = (await _client.GetFromJsonAsync<ApiResponse<UserResponse>>("/api/auth/me"))!.Data!;

        Assert.Equal(updated.AvatarUrl, byId.AvatarUrl);
        Assert.Equal(updated.AvatarUrl, list.Items.Single(u => u.Id == _actorId).AvatarUrl);
        Assert.Equal(updated.AvatarUrl, me.AvatarUrl);
    }
}
