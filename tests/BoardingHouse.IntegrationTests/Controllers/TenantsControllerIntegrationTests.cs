using System.Net;
using System.Net.Http.Json;
using BoardingHouse.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Domain.Organizations;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Auth;
using BoardingHouse.Application.DTOs.Leases;
using BoardingHouse.Application.DTOs.TenantProfiles;
using BoardingHouse.Application.DTOs.Tenants;
using BoardingHouse.Application.DTOs.Users;
using BoardingHouse.Application.Services;
using BoardingHouse.Application.Services.EmailVerification;
using static BoardingHouse.IntegrationTests.Fixtures.TestJson;

namespace BoardingHouse.IntegrationTests.Controllers;

public class TenantsControllerIntegrationTests(PostgresApiFactory factory)
    : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private const string Url = "/api/tenants";
    private const string Password = TestAuth.Password;

    private readonly HttpClient _admin = factory.CreateClient();

    private Guid _organizationA;
    private Guid _organizationB;

    public async Task InitializeAsync()
    {
        await factory.ResetAsync();

        await factory.LoginAsPlatformAdminAsync(_admin);

        _organizationA = await CreateOrganizationAsync("Org A");
        _organizationB = await CreateOrganizationAsync("Org B");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task WithContextAsync(Func<AppDbContext, Task> action)
    {
        using var scope = factory.Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private async Task<Guid> CreateOrganizationAsync(string name)
    {
        var organization = TestEntities.New<Organization>(new { Name = name, CreatedBy = SentinelActors.System });
        await WithContextAsync(async context =>
        {
            context.Organizations.Add(organization);
            await context.SaveChangesAsync();
        });
        return organization.Id;
    }

    private static CreateTenantRequest ValidCreateRequest(Guid organizationId, string phone = "0912345678") => new()
    {
        OrganizationId = organizationId,
        FullName = "Nguyen Van A",
        Phone = phone,
        Password = Password,
        PasswordConfirmation = Password
    };

    private static Task<HttpResponseMessage> PostTenantAsync(HttpClient client, CreateTenantRequest request) =>
        client.PostAsJsonAsync(Url, request, JsonOptions);

    private static async Task<TenantResponse> CreateTenantAsync(HttpClient client, CreateTenantRequest request)
    {
        var response = await PostTenantAsync(client, request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await ReadDataAsync<TenantResponse>(response);
    }

    private async Task<Guid> CreateRoomAsync(Guid organizationId, string roomNumber)
    {
        var propertyId = await _admin.CreatePropertyAsync(organizationId, $"Property {Guid.NewGuid():N}");
        return await _admin.CreateRoomAsync(propertyId, roomNumber);
    }

    private static async Task<HttpResponseMessage> CreateDraftLeaseAsync(HttpClient client, Guid roomId, Guid tenantUserId) =>
        await client.PostAsJsonAsync("/api/leases", new CreateLeaseRequest
        {
            RoomId = roomId,
            StartDate = new DateOnly(2026, 11, 1),
            Tenants = [new CreateLeaseTenantRequest { UserId = tenantUserId, IsRepresentative = true }]
        }, JsonOptions);

    [Fact]
    public async Task Create_WithoutEmail_Returns201_AndTenantCanLogInByPhone()
    {
        var staff = await factory.CreateOrganizationMemberClientAsync(_organizationA);

        var response = await PostTenantAsync(staff, ValidCreateRequest(_organizationA, phone: "+84 912.345.678") with
        {
            Profile = new UpdateTenantProfileRequest
            {
                IdentityType = IdentityType.CitizenIdentityCard,
                IdentityNumber = "001095012345",
                DateOfBirth = new DateOnly(1995, 6, 20)
            }
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var tenant = await ReadDataAsync<TenantResponse>(response);
        Assert.Equal($"/api/tenants/{tenant.Id}", response.Headers.Location?.AbsolutePath);
        Assert.Null(tenant.Email);
        Assert.Equal("0912345678", tenant.Phone);
        Assert.Equal("001095012345", tenant.Profile!.IdentityNumber);
        Assert.Empty(tenant.Leases);

        await WithContextAsync(async context =>
        {
            Assert.False(await context.UserRoles.AnyAsync(ur => ur.UserId == tenant.Id));
            Assert.False(await context.OrganizationMembers.AnyAsync(m => m.UserId == tenant.Id));
        });

        var tenantClient = factory.CreateClient();
        await tenantClient.LoginAsync("0912 345 678");

        var me = await ReadDataAsync<UserResponse>(await tenantClient.GetAsync("/api/auth/me"));
        Assert.Equal(tenant.Id, me.Id);
        Assert.Null(me.Email);
    }

    [Fact]
    public async Task Create_WithEmail_StoresItLowercased()
    {
        var tenant = await CreateTenantAsync(_admin, ValidCreateRequest(_organizationA) with { Email = " Tenant@Test.COM " });

        Assert.Equal("tenant@test.com", tenant.Email);
    }

    [Fact]
    public async Task Create_WithEmail_SendsConfirmationLink_AndLookupShowsWhenItIsConfirmed()
    {
        await CreateTenantAsync(_admin, ValidCreateRequest(_organizationA) with { Email = "tenant@test.com" });
        await factory.RunBackgroundJobsAsync();

        var mail = Assert.Single(factory.Email.Sent);
        Assert.Equal("tenant@test.com", mail.To);
        Assert.Equal(EmailVerificationTemplates.ConfirmationSubject, mail.Subject);
        Assert.False((await ReadDataAsync<TenantLookupResponse>(
            await _admin.GetAsync($"{Url}/lookup?email=tenant@test.com"))).EmailVerified);

        await factory.CreateClient().LoginAsync("tenant@test.com");

        var verify = await _admin.PostAsJsonAsync("/api/auth/verify-email",
            new VerifyEmailRequest { Token = EmailVerificationApiFactory.TokenIn(mail) });
        Assert.Equal(HttpStatusCode.NoContent, verify.StatusCode);
        Assert.True((await ReadDataAsync<TenantLookupResponse>(
            await _admin.GetAsync($"{Url}/lookup?email=tenant@test.com"))).EmailVerified);
    }

    [Fact]
    public async Task Create_WithEmailOnly_Returns201_WithoutPhone_AndQueuesConfirmationLink()
    {
        var response = await PostTenantAsync(_admin, ValidCreateRequest(_organizationA) with { Phone = null, Email = "email-only@test.com" });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var tenant = await ReadDataAsync<TenantResponse>(response);
        Assert.Null(tenant.Phone);
        Assert.Equal("email-only@test.com", tenant.Email);
        Assert.Empty(factory.Email.Sent);
        Assert.Equal(1, factory.BackgroundJobs.PendingCount);

        await factory.RunBackgroundJobsAsync();
        Assert.Equal("email-only@test.com", Assert.Single(factory.Email.Sent).To);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", " ")]
    public async Task Create_WithoutPhoneOrEmail_Returns400_AndDoesNotCreateUser(string? phone, string? email)
    {
        var response = await PostTenantAsync(_admin, ValidCreateRequest(_organizationA) with { Phone = phone, Email = email });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await WithContextAsync(async context =>
            Assert.False(await context.Users.AnyAsync(u => u.FullName == "Nguyen Van A")));
    }

    [Fact]
    public async Task Create_WithEmailOnly_EmailAlreadyUsed_Returns409()
    {
        await factory.CreateClient().RegisterAsync("Registered User", "taken@test.com", "0900000001");

        var response = await PostTenantAsync(_admin, ValidCreateRequest(_organizationA) with { Phone = null, Email = "taken@test.com" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Create_WithoutEmail_SendsNothing()
    {
        await CreateTenantAsync(_admin, ValidCreateRequest(_organizationA));
        await factory.RunBackgroundJobsAsync();

        Assert.Empty(factory.Email.Sent);
    }

    [Fact]
    public async Task Create_PhoneAlreadyUsed_Returns409()
    {
        await CreateTenantAsync(_admin, ValidCreateRequest(_organizationA, phone: "0912345678"));

        var response = await PostTenantAsync(_admin, ValidCreateRequest(_organizationB, phone: "+84912345678"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Create_EmailAlreadyUsedBySelfRegisteredUser_Returns409()
    {
        await factory.CreateClient().RegisterAsync("Registered User", "taken@test.com", "0900000001");

        var response = await PostTenantAsync(_admin, ValidCreateRequest(_organizationA) with { Email = "TAKEN@test.com" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Create_ProfileIdentityTaken_Returns409_AndDoesNotCreateUser()
    {
        var profile = new UpdateTenantProfileRequest
        {
            IdentityType = IdentityType.CitizenIdentityCard,
            IdentityNumber = "001095012345"
        };
        await CreateTenantAsync(_admin, ValidCreateRequest(_organizationA, phone: "0911111111") with { Profile = profile });

        var response = await PostTenantAsync(_admin, ValidCreateRequest(_organizationA, phone: "0922222222") with { Profile = profile });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        await WithContextAsync(async context =>
            Assert.False(await context.Users.AnyAsync(u => u.Phone == "0922222222")));
    }

    [Fact]
    public async Task Create_EmptyProfile_Returns400_AndDoesNotCreateUser()
    {
        var response = await PostTenantAsync(_admin, ValidCreateRequest(_organizationA) with { Profile = new UpdateTenantProfileRequest() });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await WithContextAsync(async context =>
            Assert.False(await context.Users.AnyAsync(u => u.Phone == "0912345678")));
    }

    [Fact]
    public async Task Create_OrganizationOutsideScope_Returns404()
    {
        var staffOfA = await factory.CreateOrganizationMemberClientAsync(_organizationA);

        var response = await PostTenantAsync(staffOfA, ValidCreateRequest(_organizationB));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Create_OrganizationFromHeader_UsesIt()
    {
        var staffOfA = await factory.CreateOrganizationMemberClientAsync(_organizationA);
        var request = new HttpRequestMessage(HttpMethod.Post, Url)
        {
            Content = JsonContent.Create(ValidCreateRequest(_organizationA) with { OrganizationId = null }, options: JsonOptions)
        };
        request.Headers.Add("X-Organization-Id", _organizationA.ToString());

        var response = await staffOfA.SendAsync(request);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Create_WithoutOrganization_Returns400()
    {
        var response = await PostTenantAsync(_admin, ValidCreateRequest(_organizationA) with { OrganizationId = null });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("0912345678")]
    [InlineData("%2B84912345678")]
    [InlineData("%2B84%20912.345.678")]
    public async Task Lookup_ByPhoneInAnyFormat_ReturnsMaskedTenant(string phoneQuery)
    {
        var tenant = await CreateTenantAsync(_admin, ValidCreateRequest(_organizationA) with { Email = "nguyenvana@gmail.com" });
        var staffOfB = await factory.CreateOrganizationMemberClientAsync(_organizationB);

        var response = await staffOfB.GetAsync($"{Url}/lookup?phone={phoneQuery}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var found = await ReadDataAsync<TenantLookupResponse>(response);
        Assert.Equal(tenant.Id, found.Id);
        Assert.Equal("Nguyen Van A", found.FullName);
        Assert.Equal("091****678", found.MaskedPhone);
        Assert.Equal("ng***@gmail.com", found.MaskedEmail);
        Assert.False(found.HasTenantProfile);
        Assert.True(found.IsActive);

        var json = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("0912345678", json);
        Assert.DoesNotContain("nguyenvana", json);
    }

    [Fact]
    public async Task Lookup_ByEmailIgnoringCase_ReturnsTenantWithProfileFlag()
    {
        await CreateTenantAsync(_admin, ValidCreateRequest(_organizationA) with
        {
            Email = "tenant@test.com",
            Profile = new UpdateTenantProfileRequest { PermanentAddress = "12 Nguyen Trai" }
        });

        var response = await _admin.GetAsync($"{Url}/lookup?email=TENANT@test.com");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True((await ReadDataAsync<TenantLookupResponse>(response)).HasTenantProfile);
    }

    [Fact]
    public async Task Lookup_UnknownPhone_Returns404()
    {
        var response = await _admin.GetAsync($"{Url}/lookup?phone=0999999999");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Lookup_PartialPhone_Returns404()
    {
        await CreateTenantAsync(_admin, ValidCreateRequest(_organizationA));

        var response = await _admin.GetAsync($"{Url}/lookup?phone=0912345");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("?phone=0912345678&email=tenant@test.com")]
    [InlineData("?phone=abc")]
    public async Task Lookup_InvalidQuery_Returns400(string queryString)
    {
        var response = await _admin.GetAsync($"{Url}/lookup{queryString}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task GetAll_ReturnsTenantsOfOwnOrganization_AndEachOpensItsDetail()
    {
        var staff = await factory.CreateOrganizationMemberClientAsync(_organizationA);
        var tenant = await CreateTenantAsync(staff, ValidCreateRequest(_organizationA));
        var hidden = await CreateTenantAsync(_admin, ValidCreateRequest(_organizationB, phone: "0987654321"));
        await CreateDraftLeaseAsync(_admin, await CreateRoomAsync(_organizationA, "101"), tenant.Id);
        await CreateDraftLeaseAsync(_admin, await CreateRoomAsync(_organizationB, "101"), hidden.Id);

        var response = await staff.GetAsync($"{Url}?search=101&status=upcoming");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("\"status\":\"upcoming\"", await response.Content.ReadAsStringAsync());
        var item = Assert.Single((await ReadDataAsync<PagedResult<TenantListItemResponse>>(response)).Items);
        Assert.Equal(tenant.Id, item.Id);
        Assert.Equal(_organizationA, Assert.Single(item.Stays).OrganizationId);
        Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync($"{Url}/{item.Id}")).StatusCode);
    }

    [Fact]
    public async Task GetAll_OrganizationOutsideScope_Returns404()
    {
        var staff = await factory.CreateOrganizationMemberClientAsync(_organizationA);

        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync($"{Url}?organizationId={_organizationB}")).StatusCode);

        using var request = new HttpRequestMessage(HttpMethod.Get, Url);
        request.Headers.Add("X-Organization-Id", _organizationB.ToString());
        Assert.Equal(HttpStatusCode.NotFound, (await staff.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task Get_TenantOnlyRentingInAnotherOrganization_Returns404()
    {
        var tenant = await CreateTenantAsync(_admin, ValidCreateRequest(_organizationB));
        var roomInB = await CreateRoomAsync(_organizationB, "B-101");
        Assert.Equal(HttpStatusCode.Created, (await CreateDraftLeaseAsync(_admin, roomInB, tenant.Id)).StatusCode);
        var staffOfA = await factory.CreateOrganizationMemberClientAsync(_organizationA);

        var getResponse = await staffOfA.GetAsync($"{Url}/{tenant.Id}");
        var patchResponse = await staffOfA.PatchAsJsonAsync(
            $"{Url}/{tenant.Id}/profile", new UpdateTenantProfileRequest { PermanentAddress = "Hacked" }, JsonOptions);

        Assert.Equal(HttpStatusCode.NotFound, getResponse.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, patchResponse.StatusCode);
    }

    [Fact]
    public async Task Get_TenantCreatedByOwnOrganization_Returns404UntilAddedToLease()
    {
        var staffOfA = await factory.CreateOrganizationMemberClientAsync(_organizationA);
        var tenant = await CreateTenantAsync(staffOfA, ValidCreateRequest(_organizationA));

        Assert.Equal(HttpStatusCode.NotFound, (await staffOfA.GetAsync($"{Url}/{tenant.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staffOfA.PatchAsJsonAsync(
            $"{Url}/{tenant.Id}/profile", new UpdateTenantProfileRequest { PermanentAddress = "x" }, JsonOptions)).StatusCode);

        var roomInA = await CreateRoomAsync(_organizationA, "A-101");
        Assert.Equal(HttpStatusCode.Created, (await CreateDraftLeaseAsync(staffOfA, roomInA, tenant.Id)).StatusCode);

        var response = await staffOfA.GetAsync($"{Url}/{tenant.Id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var fetched = await ReadDataAsync<TenantResponse>(response);
        Assert.Equal("0912345678", fetched.Phone);
        Assert.Null(fetched.Profile);
        Assert.Single(fetched.Leases);
    }

    [Fact]
    public async Task Get_TenantOfDraftLease_ListsOnlyLeasesInScope()
    {
        var staffOfA = await factory.CreateOrganizationMemberClientAsync(_organizationA);
        var staffOfB = await factory.CreateOrganizationMemberClientAsync(_organizationB);
        var tenant = await CreateTenantAsync(staffOfA, ValidCreateRequest(_organizationA));

        Assert.Equal(HttpStatusCode.NotFound, (await staffOfB.GetAsync($"{Url}/{tenant.Id}")).StatusCode);

        var roomInA = await CreateRoomAsync(_organizationA, "A-101");
        var roomInB = await CreateRoomAsync(_organizationB, "B-201");
        Assert.Equal(HttpStatusCode.Created, (await CreateDraftLeaseAsync(_admin, roomInA, tenant.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await CreateDraftLeaseAsync(_admin, roomInB, tenant.Id)).StatusCode);

        var seenByB = await ReadDataAsync<TenantResponse>(await staffOfB.GetAsync($"{Url}/{tenant.Id}"));
        var lease = Assert.Single(seenByB.Leases);
        Assert.Equal(_organizationB, lease.OrganizationId);
        Assert.Equal("B-201", lease.RoomNumber);
        Assert.Equal(LeaseStatus.Draft, lease.Status);

        var seenByAdmin = await ReadDataAsync<TenantResponse>(await _admin.GetAsync($"{Url}/{tenant.Id}"));
        Assert.Equal(2, seenByAdmin.Leases.Count);
    }

    [Fact]
    public async Task Get_UnknownUser_Returns404()
    {
        var response = await _admin.GetAsync($"{Url}/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task UpdateProfile_TenantInScope_UpsertsProfileWithPartialSemantics()
    {
        var staffOfA = await factory.CreateOrganizationMemberClientAsync(_organizationA);
        var tenant = await CreateTenantAsync(staffOfA, ValidCreateRequest(_organizationA));
        var roomInA = await CreateRoomAsync(_organizationA, "A-103");
        Assert.Equal(HttpStatusCode.Created, (await CreateDraftLeaseAsync(staffOfA, roomInA, tenant.Id)).StatusCode);

        var created = await staffOfA.PatchAsJsonAsync($"{Url}/{tenant.Id}/profile", new UpdateTenantProfileRequest
        {
            IdentityType = IdentityType.Passport,
            IdentityNumber = "b1234567",
            EmergencyContactName = "Mother"
        }, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);

        var updated = await staffOfA.PatchAsJsonAsync(
            $"{Url}/{tenant.Id}/profile", new UpdateTenantProfileRequest { EmergencyContactName = null }, JsonOptions);

        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var profile = await ReadDataAsync<TenantProfileResponse>(updated);
        Assert.Equal(tenant.Id, profile.UserId);
        Assert.Equal("B1234567", profile.IdentityNumber);
        Assert.Null(profile.EmergencyContactName);
    }

    [Fact]
    public async Task UpdateProfile_TenantAddedToOwnLease_Returns200()
    {
        var tenant = await CreateTenantAsync(_admin, ValidCreateRequest(_organizationB));
        var roomInA = await CreateRoomAsync(_organizationA, "A-102");
        Assert.Equal(HttpStatusCode.Created, (await CreateDraftLeaseAsync(_admin, roomInA, tenant.Id)).StatusCode);
        var staffOfA = await factory.CreateOrganizationMemberClientAsync(_organizationA);

        var response = await staffOfA.PatchAsJsonAsync(
            $"{Url}/{tenant.Id}/profile", new UpdateTenantProfileRequest { PermanentAddress = "12 Nguyen Trai" }, JsonOptions);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task UserWithoutRole_Returns403OnEveryEndpoint()
    {
        var tenant = await CreateTenantAsync(_admin, ValidCreateRequest(_organizationA));
        var tenantClient = factory.CreateClient();
        await tenantClient.LoginAsync("0912345678");

        var responses = new[]
        {
            await tenantClient.GetAsync(Url),
            await tenantClient.GetAsync($"{Url}/lookup?phone=0912345678"),
            await tenantClient.GetAsync($"{Url}/{tenant.Id}"),
            await PostTenantAsync(tenantClient, ValidCreateRequest(_organizationA, phone: "0933333333")),
            await tenantClient.PatchAsJsonAsync(
                $"{Url}/{tenant.Id}/profile", new UpdateTenantProfileRequest { PermanentAddress = "x" }, JsonOptions)
        };

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode));
    }

    [Fact]
    public async Task Unauthenticated_Returns401()
    {
        var response = await factory.CreateClient().GetAsync($"{Url}/lookup?phone=0912345678");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task CreatedTenant_CanBeAddedToDraftLeaseByStaff()
    {
        var staffOfA = await factory.CreateOrganizationMemberClientAsync(_organizationA);
        var roomInA = await CreateRoomAsync(_organizationA, "A-301");

        var tenant = await CreateTenantAsync(staffOfA, ValidCreateRequest(_organizationA));
        var found = await ReadDataAsync<TenantLookupResponse>(await staffOfA.GetAsync($"{Url}/lookup?phone=0912345678"));
        var leaseResponse = await CreateDraftLeaseAsync(staffOfA, roomInA, found.Id);

        Assert.Equal(HttpStatusCode.Created, leaseResponse.StatusCode);
        var lease = await ReadDataAsync<LeaseResponse>(leaseResponse);
        var leaseTenant = Assert.Single(lease.Tenants);
        Assert.Equal(tenant.Id, leaseTenant.UserId);
        Assert.Equal("0912345678", leaseTenant.Phone);
    }

    [Fact]
    public async Task Lookup_OverLimit_Returns429()
    {
        var staffOfA = await factory.CreateOrganizationMemberClientAsync(_organizationA);

        for (var i = 0; i < TenantService.LookupLimit; i++)
        {
            Assert.Equal(HttpStatusCode.NotFound, (await staffOfA.GetAsync($"{Url}/lookup?phone=0999999999")).StatusCode);
        }

        var response = await staffOfA.GetAsync($"{Url}/lookup?phone=0999999999");

        Assert.Equal((HttpStatusCode)429, response.StatusCode);
    }
}
