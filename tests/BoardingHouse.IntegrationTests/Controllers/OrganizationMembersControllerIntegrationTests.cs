using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BoardingHouse.Api.Common;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.Services;
using BoardingHouse.Application.Services.Caching;
using BoardingHouse.Application.DTOs.Organizations;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.IntegrationTests.Fixtures;

namespace BoardingHouse.IntegrationTests.Controllers;

public class OrganizationMembersControllerIntegrationTests(PostgresApiFactory factory)
    : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private readonly HttpClient _client = factory.CreateClient();

    private Guid _actorId;

    public async Task InitializeAsync()
    {
        await factory.ResetAsync();
        _actorId = await factory.LoginAsPlatformAdminAsync(_client);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private Task<Guid> CreateOrganizationAsync() => _client.CreateOrganizationAsync("Test Organization", _actorId);

    private async Task<Guid> RegisterUserAsync(string email, string phone) =>
        (await _client.RegisterAsync("Member User", email, phone)).UserId;

    private async Task<Guid> GetRoleIdBySlugAsync(string slug)
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var role = await context.Roles.SingleAsync(r => r.Slug == slug);

        return role.Id;
    }

    // Logged-in member of `organizationId` holding the given organization role (organization_admin: an owner).
    private async Task<HttpClient> CreateMemberClientAsync(Guid organizationId, string roleSlug, string email, string phone)
    {
        var client = factory.CreateClient();
        var (userId, _) = await client.RegisterAsync("Member User", email, phone);
        await factory.AddOrganizationMemberAsync(organizationId, userId, roleSlug);
        await client.LoginAsync(email);
        return client;
    }

    private async Task<Guid> GetMemberIdAsync(Guid organizationId, Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        return await context.OrganizationMembers
            .Where(m => m.OrganizationId == organizationId && m.UserId == userId)
            .Select(m => m.Id)
            .SingleAsync();
    }

    private static Task<HttpResponseMessage> GetMembersAsync(HttpClient client, Guid organizationId) =>
        client.GetAsync($"/api/organizations/{organizationId}/members");

    [Fact]
    public async Task DeactivatedOrganization_CutsOffItsMembersUntilReactivated()
    {
        var organizationId = await CreateOrganizationAsync();
        var member = await CreateMemberClientAsync(organizationId, "organization_admin", "admin-of-org@test.com", "0900000011");
        var propertyId = await member.CreatePropertyAsync(organizationId, "House");

        var deactivate = await _client.PatchAsJsonAsync($"/api/organizations/{organizationId}", new { isActive = false });
        var members = await GetMembersAsync(member, organizationId);
        var create = await member.PostAsJsonAsync("/api/properties", new { organizationId, name = "Another house" });
        var update = await member.PatchAsJsonAsync($"/api/properties/{propertyId}", new { name = "Renamed" });
        var byPlatform = await GetMembersAsync(_client, organizationId);

        Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);
        Assert.All([members, create, update], r => Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode));
        Assert.Equal(HttpStatusCode.OK, byPlatform.StatusCode);

        await _client.PatchAsJsonAsync($"/api/organizations/{organizationId}", new { isActive = true });
        Assert.Equal(HttpStatusCode.OK, (await GetMembersAsync(member, organizationId)).StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CutOffOrganization_StaleCachedMembership_GrantsNothing(bool delete)
    {
        var organizationId = await CreateOrganizationAsync();
        var (member, userId) = await factory.RegisterAndLoginAsync("Member User");
        await factory.AddOrganizationMemberAsync(organizationId, userId, "organization_admin");
        Assert.Equal(HttpStatusCode.OK, (await GetMembersAsync(member, organizationId)).StatusCode);

        using var scope = factory.Services.CreateScope();
        var cache = scope.ServiceProvider.GetRequiredService<IOrganizationMembershipCache>();
        var stale = await cache.GetAsync(userId);
        Assert.NotNull(stale);

        var cutOff = delete
            ? await _client.DeleteAsync($"/api/organizations/{organizationId}")
            : await _client.PatchAsJsonAsync($"/api/organizations/{organizationId}", new { isActive = false });
        Assert.True(cutOff.IsSuccessStatusCode);
        await cache.SetAsync(userId, stale);

        Assert.Equal(HttpStatusCode.Forbidden, (await GetMembersAsync(member, organizationId)).StatusCode);
    }

    [Fact]
    public async Task DeactivatedOrganization_KeepsItsMembersAccessToTheirOtherOrganizations()
    {
        var organizationId = await CreateOrganizationAsync();
        var member = factory.CreateClient();
        var (userId, email) = await member.RegisterAsync("Member User", "admin-of-two@test.com", "0900000012");
        await factory.AddOrganizationMemberAsync(organizationId, userId, "organization_admin");
        var otherOrganizationId = await _client.CreateOrganizationAsync("Other Organization", userId);
        await member.LoginAsync(email);
        Assert.Equal(HttpStatusCode.OK, (await GetMembersAsync(member, organizationId)).StatusCode);

        await _client.PatchAsJsonAsync($"/api/organizations/{organizationId}", new { isActive = false });

        Assert.Equal(HttpStatusCode.NotFound, (await GetMembersAsync(member, organizationId)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await GetMembersAsync(member, otherOrganizationId)).StatusCode);
    }

    [Fact]
    public async Task ChangeIsActive_ByOrganizationAdmin_Returns403_ButOtherFieldsStillWork()
    {
        var organizationId = await CreateOrganizationAsync();
        var member = await CreateMemberClientAsync(organizationId, "organization_admin", "admin-of-org@test.com", "0900000011");

        var deactivate = await member.PatchAsJsonAsync($"/api/organizations/{organizationId}", new { isActive = false });
        var rename = await member.PatchAsJsonAsync($"/api/organizations/{organizationId}", new { name = "Renamed", isActive = true });

        Assert.Equal(HttpStatusCode.Forbidden, deactivate.StatusCode);
        Assert.Equal(HttpStatusCode.OK, rename.StatusCode);
    }

    [Fact]
    public async Task DeleteOrganization_WithProperties_Returns409_ThenCutsOffMembersOnceEmpty()
    {
        var organizationId = await CreateOrganizationAsync();
        var member = await CreateMemberClientAsync(organizationId, "organization_admin", "admin-of-org@test.com", "0900000011");
        var propertyId = await member.CreatePropertyAsync(organizationId, "House");

        Assert.Equal(HttpStatusCode.Conflict, (await _client.DeleteAsync($"/api/organizations/{organizationId}")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await member.DeleteAsync($"/api/properties/{propertyId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"/api/organizations/{organizationId}")).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await member.GetAsync($"/api/properties?organizationId={organizationId}")).StatusCode);
    }

    [Fact]
    public async Task DeleteOrganization_WhileAPropertyIsCreated_NeverLeavesAPropertyBehind()
    {
        for (var i = 0; i < 10; i++)
        {
            var organizationId = await _client.CreateOrganizationAsync($"Organization {i}", _actorId);

            var responses = await Task.WhenAll(
                _client.PostAsJsonAsync("/api/properties", new { organizationId, name = "House" }),
                _client.DeleteAsync($"/api/organizations/{organizationId}"));

            var outcome = (Create: responses[0].StatusCode, Delete: responses[1].StatusCode);
            Assert.Contains(outcome, new[]
            {
                (HttpStatusCode.Created, HttpStatusCode.Conflict),
                (HttpStatusCode.NotFound, HttpStatusCode.NoContent)
            });
        }
    }

    [Fact]
    public async Task AddMember_OrganizationScopedRole_Returns201()
    {
        var organizationId = await CreateOrganizationAsync();
        var userId = await RegisterUserAsync("member1@test.com", "0900000001");
        var roleId = await GetRoleIdBySlugAsync("organization_staff");

        var response = await _client.PostAsJsonAsync(
            $"/api/organizations/{organizationId}/members",
            new AddOrganizationMemberRequest { UserId = userId, RoleId = roleId });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<ApiResponse<OrganizationMemberResponse>>())?.Data;
        Assert.NotNull(body);
        Assert.Equal(userId, body!.UserId);
        Assert.Equal(roleId, body.RoleId);
        Assert.Equal("organization_staff", body.RoleSlug);
    }

    [Fact]
    public async Task AddMember_PlatformScopedRole_Returns400()
    {
        var organizationId = await CreateOrganizationAsync();
        var userId = await RegisterUserAsync("member2@test.com", "0900000002");
        var roleId = await GetRoleIdBySlugAsync("platform_admin");

        var response = await _client.PostAsJsonAsync(
            $"/api/organizations/{organizationId}/members",
            new AddOrganizationMemberRequest { UserId = userId, RoleId = roleId });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task AddMember_AlreadyAMember_Returns409()
    {
        var organizationId = await CreateOrganizationAsync();
        var userId = await RegisterUserAsync("member3@test.com", "0900000003");
        var roleId = await GetRoleIdBySlugAsync("organization_staff");
        var request = new AddOrganizationMemberRequest { UserId = userId, RoleId = roleId };

        var firstResponse = await _client.PostAsJsonAsync($"/api/organizations/{organizationId}/members", request);
        var secondResponse = await _client.PostAsJsonAsync($"/api/organizations/{organizationId}/members", request);

        Assert.Equal(HttpStatusCode.Created, firstResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, secondResponse.StatusCode);
    }

    [Fact]
    public async Task UpdateMemberRole_ToPlatformScopedRole_Returns400()
    {
        var organizationId = await CreateOrganizationAsync();
        var userId = await RegisterUserAsync("member4@test.com", "0900000004");
        var staffRoleId = await GetRoleIdBySlugAsync("organization_staff");
        var addResponse = await _client.PostAsJsonAsync(
            $"/api/organizations/{organizationId}/members",
            new AddOrganizationMemberRequest { UserId = userId, RoleId = staffRoleId });
        var member = (await addResponse.Content.ReadFromJsonAsync<ApiResponse<OrganizationMemberResponse>>())?.Data;

        var platformRoleId = await GetRoleIdBySlugAsync("platform_staff");
        var response = await _client.PutAsJsonAsync(
            $"/api/organizations/{organizationId}/members/{member!.Id}",
            new UpdateOrganizationMemberRequest { RoleId = platformRoleId });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task UpdateMemberRole_OrganizationScopedRole_Returns200WithUpdatedRole()
    {
        var organizationId = await CreateOrganizationAsync();
        var userId = await RegisterUserAsync("member5@test.com", "0900000005");
        var staffRoleId = await GetRoleIdBySlugAsync("organization_staff");
        var addResponse = await _client.PostAsJsonAsync(
            $"/api/organizations/{organizationId}/members",
            new AddOrganizationMemberRequest { UserId = userId, RoleId = staffRoleId });
        var member = (await addResponse.Content.ReadFromJsonAsync<ApiResponse<OrganizationMemberResponse>>())?.Data;

        var adminRoleId = await GetRoleIdBySlugAsync("organization_admin");
        var response = await _client.PutAsJsonAsync(
            $"/api/organizations/{organizationId}/members/{member!.Id}",
            new UpdateOrganizationMemberRequest { RoleId = adminRoleId });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = (await response.Content.ReadFromJsonAsync<ApiResponse<OrganizationMemberResponse>>())?.Data;
        Assert.Equal("organization_admin", updated!.RoleSlug);
    }

    [Fact]
    public async Task UpdateMemberRole_ToOwnerWhileTheUserIsDeleted_Returns404AndKeepsTheRole()
    {
        var organizationId = await CreateOrganizationAsync();
        var userId = await RegisterUserAsync("member@test.com", "0900000005");
        await factory.AddOrganizationMemberAsync(organizationId, userId, "organization_staff");
        var memberId = await GetMemberIdAsync(organizationId, userId);
        var ownerRoleId = await GetRoleIdBySlugAsync("organization_admin");

        var response = await factory.SendWhileUserIsDeletedAsync(userId, () => _client.PutAsJsonAsync(
            $"/api/organizations/{organizationId}/members/{memberId}",
            new UpdateOrganizationMemberRequest { RoleId = ownerRoleId }));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var roleId = await context.OrganizationMembers.IgnoreQueryFilters()
            .Where(m => m.Id == memberId).Select(m => m.RoleId).SingleAsync();
        Assert.Equal(await GetRoleIdBySlugAsync("organization_staff"), roleId);
    }

    [Fact]
    public async Task RemoveMember_SoftDeletesAndAllowsReAdding()
    {
        var organizationId = await CreateOrganizationAsync();
        var userId = await RegisterUserAsync("member6@test.com", "0900000006");
        var roleId = await GetRoleIdBySlugAsync("organization_staff");
        var addResponse = await _client.PostAsJsonAsync(
            $"/api/organizations/{organizationId}/members",
            new AddOrganizationMemberRequest { UserId = userId, RoleId = roleId });
        var member = (await addResponse.Content.ReadFromJsonAsync<ApiResponse<OrganizationMemberResponse>>())?.Data;

        var deleteResponse = await _client.DeleteAsync($"/api/organizations/{organizationId}/members/{member!.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);

        var listResponse = await _client.GetAsync($"/api/organizations/{organizationId}/members");
        var list = (await listResponse.Content.ReadFromJsonAsync<ApiResponse<PagedResult<OrganizationMemberResponse>>>())?.Data;
        Assert.DoesNotContain(list!.Items, m => m.Id == member.Id);

        var reAddResponse = await _client.PostAsJsonAsync(
            $"/api/organizations/{organizationId}/members",
            new AddOrganizationMemberRequest { UserId = userId, RoleId = roleId });
        Assert.Equal(HttpStatusCode.Created, reAddResponse.StatusCode);
    }

    [Fact]
    public async Task GetMembers_AuthenticatedWithoutOrganizationMemberReadPermission_Returns403()
    {
        var organizationId = await CreateOrganizationAsync();

        var (unprivilegedClient, _) = await factory.RegisterAndLoginAsync("No Permission User");

        var response = await unprivilegedClient.GetAsync($"/api/organizations/{organizationId}/members");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task GetMembers_SearchesByEmailAndName()
    {
        var organizationId = await CreateOrganizationAsync();
        var (annaId, _) = await _client.RegisterAsync("Anna Nguyen", "first@test.com");
        var (binhId, _) = await _client.RegisterAsync("Binh Tran", "second@test.com");
        await factory.AddOrganizationMemberAsync(organizationId, annaId, "organization_staff");
        await factory.AddOrganizationMemberAsync(organizationId, binhId, "organization_staff");

        async Task<IEnumerable<Guid>> SearchAsync(string search) =>
            (await TestJson.ReadDataAsync<PagedResult<OrganizationMemberResponse>>(
                await _client.GetAsync($"/api/organizations/{organizationId}/members?search={search}"))).Items.Select(m => m.UserId);

        Assert.Equal([annaId], await SearchAsync("anna"));
        Assert.Equal([binhId], await SearchAsync("SECOND@"));
        Assert.Empty(await SearchAsync("nobody"));
    }

    [Fact]
    public async Task GetMembers_PageSizeSmallerThanTotal_ReturnsCorrectPageAndTotalItems()
    {
        var organizationId = await CreateOrganizationAsync();
        var roleId = await GetRoleIdBySlugAsync("organization_staff");

        var firstUserId = await RegisterUserAsync("member7@test.com", "0900000007");
        var secondUserId = await RegisterUserAsync("member8@test.com", "0900000008");
        await _client.PostAsJsonAsync($"/api/organizations/{organizationId}/members", new AddOrganizationMemberRequest { UserId = firstUserId, RoleId = roleId });
        await _client.PostAsJsonAsync($"/api/organizations/{organizationId}/members", new AddOrganizationMemberRequest { UserId = secondUserId, RoleId = roleId });

        var response = await _client.GetAsync($"/api/organizations/{organizationId}/members?page=1&pageSize=1");
        var result = (await response.Content.ReadFromJsonAsync<ApiResponse<PagedResult<OrganizationMemberResponse>>>())?.Data;

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Single(result!.Items);
        Assert.Equal(3, result.TotalItems);
    }

    [Fact]
    public async Task OrganizationAdmin_ManagesTheMembersOfItsOwnOrganization()
    {
        var organizationId = await CreateOrganizationAsync();
        var owner = await CreateMemberClientAsync(organizationId, "organization_admin", "owner10@test.com", "0900000010");
        var userId = await RegisterUserAsync("member11@test.com", "0900000011");
        var staffRoleId = await GetRoleIdBySlugAsync("organization_staff");

        var addResponse = await owner.PostAsJsonAsync(
            $"/api/organizations/{organizationId}/members",
            new AddOrganizationMemberRequest { UserId = userId, RoleId = staffRoleId });

        Assert.Equal(HttpStatusCode.Created, addResponse.StatusCode);
        var member = (await addResponse.Content.ReadFromJsonAsync<ApiResponse<OrganizationMemberResponse>>())!.Data!;

        var listResponse = await owner.GetAsync($"/api/organizations/{organizationId}/members");
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
        var list = (await listResponse.Content.ReadFromJsonAsync<ApiResponse<PagedResult<OrganizationMemberResponse>>>())!.Data!;
        Assert.Contains(list.Items, m => m.Id == member.Id);

        var deleteResponse = await owner.DeleteAsync($"/api/organizations/{organizationId}/members/{member.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);
    }

    [Fact]
    public async Task OrganizationAdmin_AnotherOrganization_Returns404()
    {
        var ownOrganizationId = await CreateOrganizationAsync();
        var otherOrganizationId = await CreateOrganizationAsync();
        var owner = await CreateMemberClientAsync(ownOrganizationId, "organization_admin", "owner12@test.com", "0900000012");
        var userId = await RegisterUserAsync("member13@test.com", "0900000013");
        var staffRoleId = await GetRoleIdBySlugAsync("organization_staff");
        var addResponse = await _client.PostAsJsonAsync(
            $"/api/organizations/{otherOrganizationId}/members",
            new AddOrganizationMemberRequest { UserId = userId, RoleId = staffRoleId });
        var member = (await addResponse.Content.ReadFromJsonAsync<ApiResponse<OrganizationMemberResponse>>())!.Data!;
        var otherUserId = await RegisterUserAsync("member14@test.com", "0900000014");

        var list = await owner.GetAsync($"/api/organizations/{otherOrganizationId}/members");
        var add = await owner.PostAsJsonAsync(
            $"/api/organizations/{otherOrganizationId}/members",
            new AddOrganizationMemberRequest { UserId = otherUserId, RoleId = staffRoleId });
        var update = await owner.PutAsJsonAsync(
            $"/api/organizations/{otherOrganizationId}/members/{member.Id}",
            new UpdateOrganizationMemberRequest { RoleId = staffRoleId });
        var delete = await owner.DeleteAsync($"/api/organizations/{otherOrganizationId}/members/{member.Id}");

        Assert.Equal(
            new[] { HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.NotFound },
            new[] { list.StatusCode, add.StatusCode, update.StatusCode, delete.StatusCode });
        var members = await _client.GetAsync($"/api/organizations/{otherOrganizationId}/members");
        var page = (await members.Content.ReadFromJsonAsync<ApiResponse<PagedResult<OrganizationMemberResponse>>>())!.Data!;
        Assert.Contains(page.Items, m => m.Id == member.Id);
        Assert.DoesNotContain(page.Items, m => m.UserId == otherUserId);
    }

    [Fact]
    public async Task OrganizationStaff_SeesTheMembersButCannotChangeThem()
    {
        var organizationId = await CreateOrganizationAsync();
        var staff = await CreateMemberClientAsync(organizationId, "organization_staff", "staff15@test.com", "0900000015");
        var userId = await RegisterUserAsync("member16@test.com", "0900000016");
        var staffRoleId = await GetRoleIdBySlugAsync("organization_staff");
        var ownerMemberId = await GetMemberIdAsync(organizationId, _actorId);

        var list = await staff.GetAsync($"/api/organizations/{organizationId}/members");
        var add = await staff.PostAsJsonAsync(
            $"/api/organizations/{organizationId}/members",
            new AddOrganizationMemberRequest { UserId = userId, RoleId = staffRoleId });
        var delete = await staff.DeleteAsync($"/api/organizations/{organizationId}/members/{ownerMemberId}");

        Assert.Equal(
            new[] { HttpStatusCode.OK, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden },
            new[] { list.StatusCode, add.StatusCode, delete.StatusCode });
    }

    [Fact]
    public async Task OrganizationAdmin_RemovingTheOwner_Returns409()
    {
        var organizationId = await CreateOrganizationAsync();
        var owner = await CreateMemberClientAsync(organizationId, "organization_admin", "owner17@test.com", "0900000017");
        var firstOwnerMemberId = await GetMemberIdAsync(organizationId, _actorId);

        var response = await owner.DeleteAsync($"/api/organizations/{organizationId}/members/{firstOwnerMemberId}");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task AddMember_WithoutRoleId_AddsOrganizationStaff()
    {
        var organizationId = await CreateOrganizationAsync();
        var owner = await CreateMemberClientAsync(organizationId, "organization_admin", "owner18@test.com", "0900000018");
        var userId = await RegisterUserAsync("member19@test.com", "0900000019");

        var response = await owner.PostAsJsonAsync($"/api/organizations/{organizationId}/members", new { userId });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var member = (await response.Content.ReadFromJsonAsync<ApiResponse<OrganizationMemberResponse>>())!.Data!;
        Assert.Equal((userId, "organization_staff"), (member.UserId, member.RoleSlug));
    }

    [Fact]
    public async Task OrganizationAdmin_AssigningTheOwnerRole_Returns400()
    {
        var organizationId = await CreateOrganizationAsync();
        var owner = await CreateMemberClientAsync(organizationId, "organization_admin", "owner20@test.com", "0900000020");
        var userId = await RegisterUserAsync("member21@test.com", "0900000021");
        var ownerRoleId = await GetRoleIdBySlugAsync("organization_admin");

        var addAsOwner = await owner.PostAsJsonAsync(
            $"/api/organizations/{organizationId}/members",
            new AddOrganizationMemberRequest { UserId = userId, RoleId = ownerRoleId });
        var addResponse = await owner.PostAsJsonAsync($"/api/organizations/{organizationId}/members", new { userId });
        var member = (await addResponse.Content.ReadFromJsonAsync<ApiResponse<OrganizationMemberResponse>>())!.Data!;
        var promote = await owner.PutAsJsonAsync(
            $"/api/organizations/{organizationId}/members/{member.Id}",
            new UpdateOrganizationMemberRequest { RoleId = ownerRoleId });

        Assert.Equal(HttpStatusCode.BadRequest, addAsOwner.StatusCode);
        Assert.Equal(HttpStatusCode.Created, addResponse.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, promote.StatusCode);
    }

    [Theory]
    [InlineData("0900000022")]
    [InlineData("%2B84900000022")]
    public async Task Lookup_ByPhone_ReturnsAMaskedCandidate(string phoneQuery)
    {
        var organizationId = await CreateOrganizationAsync();
        var owner = await CreateMemberClientAsync(organizationId, "organization_admin", "owner22@test.com", "0900000023");
        var userId = await RegisterUserAsync("candidate@test.com", "0900000022");

        var response = await owner.GetAsync($"/api/organizations/{organizationId}/members/lookup?phone={phoneQuery}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var candidate = (await response.Content.ReadFromJsonAsync<ApiResponse<OrganizationMemberCandidateResponse>>())!.Data!;
        Assert.Equal(userId, candidate.Id);
        Assert.Equal("090****022", candidate.MaskedPhone);
        Assert.Equal("ca***@test.com", candidate.MaskedEmail);
        Assert.True(candidate.IsActive);
        Assert.False(candidate.IsMember);
        var json = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("0900000022", json);
        Assert.DoesNotContain("candidate@", json);
    }

    [Fact]
    public async Task Lookup_ByEmailIgnoringCase_FlagsAnExistingMember()
    {
        var organizationId = await CreateOrganizationAsync();
        var owner = await CreateMemberClientAsync(organizationId, "organization_admin", "owner24@test.com", "0900000024");
        var userId = await RegisterUserAsync("member25@test.com", "0900000025");
        await owner.PostAsJsonAsync($"/api/organizations/{organizationId}/members", new { userId });

        var response = await owner.GetAsync($"/api/organizations/{organizationId}/members/lookup?email=MEMBER25@test.com");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var candidate = (await response.Content.ReadFromJsonAsync<ApiResponse<OrganizationMemberCandidateResponse>>())!.Data!;
        Assert.Equal(userId, candidate.Id);
        Assert.True(candidate.IsMember);
    }

    [Theory]
    [InlineData("?phone=0999999999", HttpStatusCode.NotFound)]
    [InlineData("?phone=0900000026", HttpStatusCode.NotFound)]
    [InlineData("", HttpStatusCode.BadRequest)]
    [InlineData("?phone=0900000026&email=owner26@test.com", HttpStatusCode.BadRequest)]
    [InlineData("?phone=abc", HttpStatusCode.BadRequest)]
    public async Task Lookup_UnknownOrInvalidQuery_ReturnsTheError(string queryString, HttpStatusCode expected)
    {
        var organizationId = await CreateOrganizationAsync();
        var owner = await CreateMemberClientAsync(organizationId, "organization_admin", "owner26@test.com", "0900000027");

        var response = await owner.GetAsync($"/api/organizations/{organizationId}/members/lookup{queryString}");

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task Lookup_OutOfScopeOrWithoutCreatePermission_IsRejected()
    {
        var ownOrganizationId = await CreateOrganizationAsync();
        var otherOrganizationId = await CreateOrganizationAsync();
        var owner = await CreateMemberClientAsync(ownOrganizationId, "organization_admin", "owner28@test.com", "0900000028");
        var staff = await CreateMemberClientAsync(ownOrganizationId, "organization_staff", "staff29@test.com", "0900000029");

        var otherOrganization = await owner.GetAsync($"/api/organizations/{otherOrganizationId}/members/lookup?phone=0900000029");
        var asStaff = await staff.GetAsync($"/api/organizations/{ownOrganizationId}/members/lookup?phone=0900000028");

        Assert.Equal(HttpStatusCode.NotFound, otherOrganization.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, asStaff.StatusCode);
    }

    [Fact]
    public async Task Lookup_OverLimit_Returns429()
    {
        var organizationId = await CreateOrganizationAsync();
        var owner = await CreateMemberClientAsync(organizationId, "organization_admin", "owner30@test.com", "0900000030");

        for (var i = 0; i < OrganizationMemberService.LookupLimit; i++)
        {
            Assert.Equal(HttpStatusCode.NotFound,
                (await owner.GetAsync($"/api/organizations/{organizationId}/members/lookup?phone=0999999999")).StatusCode);
        }

        var response = await owner.GetAsync($"/api/organizations/{organizationId}/members/lookup?phone=0999999999");

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
    }
}
