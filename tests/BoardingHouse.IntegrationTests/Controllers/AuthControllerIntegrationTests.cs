using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using BoardingHouse.Api.Common;
using BoardingHouse.Application.DTOs.Auth;
using BoardingHouse.Application.DTOs.Users;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Media;
using BoardingHouse.Domain.Organizations;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.IntegrationTests.Fixtures;

namespace BoardingHouse.IntegrationTests.Controllers;

public class AuthControllerIntegrationTests(PostgresApiFactory factory)
    : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private readonly HttpClient _client = factory.CreateClient();

    public Task InitializeAsync() => factory.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private const string Password = "password123";

    private static RegisterRequest ValidRegisterRequest(string email = "user@test.com") => new()
    {
        Email = email,
        Phone = "0900000000",
        Password = Password,
        PasswordConfirmation = Password,
        FullName = "Test User"
    };

    private static string ExtractCookie(HttpResponseMessage response, string cookieName)
    {
        var setCookieHeader = response.Headers.GetValues("Set-Cookie")
            .Single(h => h.StartsWith($"{cookieName}=", StringComparison.Ordinal));

        return setCookieHeader.Split(';')[0][$"{cookieName}=".Length..];
    }

    private static HttpRequestMessage WithCookies(HttpMethod method, string url, params (string Name, string Value)[] cookies)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Add("Cookie", string.Join("; ", cookies.Select(c => $"{c.Name}={c.Value}")));
        return request;
    }

    private static HttpRequestMessage PostWithRefreshTokenCookie(string url, string refreshTokenCookieValue)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.Add("Cookie", $"refreshToken={refreshTokenCookieValue}");
        return request;
    }

    private static void AssertAuthCookiesCleared(HttpResponseMessage response)
    {
        foreach (var cookieName in new[] { "accessToken", "refreshToken" })
        {
            var setCookieHeader = response.Headers.GetValues("Set-Cookie")
                .Single(h => h.StartsWith($"{cookieName}=", StringComparison.Ordinal));
            Assert.Contains("01 Jan 1970", setCookieHeader, StringComparison.OrdinalIgnoreCase);
        }
    }

    private async Task<(Guid UserId, string AccessTokenCookieValue, string RefreshTokenCookieValue)> RegisterAndLoginAsync(
        string email = "user@test.com", string phone = "0900000000")
    {
        var registerResponse = await _client.PostAsJsonAsync("/api/auth/register", ValidRegisterRequest(email) with { Phone = phone });
        var user = (await registerResponse.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())?.Data;

        var loginResponse = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest
        {
            Identifier = email,
            Password = Password
        });

        var accessTokenCookieValue = ExtractCookie(loginResponse, "accessToken");
        var refreshTokenCookieValue = ExtractCookie(loginResponse, "refreshToken");

        return (user!.Id, accessTokenCookieValue, refreshTokenCookieValue);
    }

    private static HttpRequestMessage AuthorizedGet(string url, string accessToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return request;
    }

    private static HttpRequestMessage AuthorizedPatch<T>(string url, string accessToken, T body)
    {
        var request = new HttpRequestMessage(HttpMethod.Patch, url)
        {
            Content = JsonContent.Create(body)
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return request;
    }

    private static string GenerateAccessTokenWithoutSubClaim()
    {
        var claims = new[] { new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()) };
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(TestJwtOptions.Secret));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: TestJwtOptions.Issuer,
            audience: TestJwtOptions.Audience,
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(15),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private async Task DeactivateUserAsync(string email)
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var user = await context.Users.SingleAsync(u => u.Email == email);
        user.SetActive(false, DateTimeOffset.UtcNow);
        await context.SaveChangesAsync();
    }

    [Fact]
    public async Task Register_ValidRequest_Returns200WithUser()
    {
        var response = await _client.PostAsJsonAsync("/api/auth/register", ValidRegisterRequest());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = (await response.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())?.Data;
        Assert.NotNull(body);
        Assert.Equal("user@test.com", body.Email);
        Assert.True(body.IsActive);
    }

    [Fact]
    public async Task Register_DuplicateEmail_Returns409()
    {
        await _client.PostAsJsonAsync("/api/auth/register", ValidRegisterRequest());

        var response = await _client.PostAsJsonAsync("/api/auth/register", ValidRegisterRequest());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Register_InvalidPayload_Returns400()
    {
        var response = await _client.PostAsJsonAsync("/api/auth/register", new RegisterRequest
        {
            Email = "not-an-email",
            Password = "123",
            PasswordConfirmation = "456",
            FullName = ""
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Login_ValidCredentials_Returns200WithUserAndSetsCookie()
    {
        await _client.PostAsJsonAsync("/api/auth/register", ValidRegisterRequest());

        var response = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest
        {
            Identifier = "user@test.com",
            Password = Password
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = (await response.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())?.Data;
        Assert.NotNull(body);
        Assert.Equal("user@test.com", body.Email);

        var setCookieHeaders = response.Headers.GetValues("Set-Cookie").ToList();
        Assert.Contains(setCookieHeaders, h => h.StartsWith("accessToken=", StringComparison.Ordinal) && h.Contains("httponly", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(setCookieHeaders, h => h.StartsWith("refreshToken=", StringComparison.Ordinal) && h.Contains("httponly", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Login_WrongPassword_Returns401()
    {
        await _client.PostAsJsonAsync("/api/auth/register", ValidRegisterRequest());

        var response = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest
        {
            Identifier = "user@test.com",
            Password = "wrong-password"
        });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Login_InactiveUser_Returns401()
    {
        await _client.PostAsJsonAsync("/api/auth/register", ValidRegisterRequest());
        await DeactivateUserAsync("user@test.com");

        var response = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest
        {
            Identifier = "user@test.com",
            Password = Password
        });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Login_UnknownEmail_Returns401()
    {
        var response = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest
        {
            Identifier = "unknown@test.com",
            Password = Password
        });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Refresh_ValidToken_Returns204AndRotatesCookies()
    {
        var (_, accessTokenCookieValue, refreshTokenCookieValue) = await RegisterAndLoginAsync();

        var response = await _client.SendAsync(PostWithRefreshTokenCookie("/api/auth/refresh-token", refreshTokenCookieValue));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.NotEqual(accessTokenCookieValue, ExtractCookie(response, "accessToken"));
        Assert.NotEqual(refreshTokenCookieValue, ExtractCookie(response, "refreshToken"));
    }

    [Fact]
    public async Task Refresh_UsedToken_Returns401AndRevokesAllActiveTokens()
    {
        var (_, _, refreshTokenCookieValue) = await RegisterAndLoginAsync();

        var firstRefreshResponse = await _client.SendAsync(PostWithRefreshTokenCookie("/api/auth/refresh-token", refreshTokenCookieValue));
        var rotatedCookieValue = ExtractCookie(firstRefreshResponse, "refreshToken");
        await AgeRotationsPastTheGracePeriodAsync();

        var reuseResponse = await _client.SendAsync(PostWithRefreshTokenCookie("/api/auth/refresh-token", refreshTokenCookieValue));

        Assert.Equal(HttpStatusCode.Unauthorized, reuseResponse.StatusCode);
        AssertAuthCookiesCleared(reuseResponse);

        var rotatedRefreshResponse = await _client.SendAsync(PostWithRefreshTokenCookie("/api/auth/refresh-token", rotatedCookieValue));

        Assert.Equal(HttpStatusCode.Unauthorized, rotatedRefreshResponse.StatusCode);
        AssertAuthCookiesCleared(rotatedRefreshResponse);
    }

    [Fact]
    public async Task Refresh_SameTokenTwiceWithinTheGracePeriod_KeepsBothSessions()
    {
        var (_, _, refreshTokenCookieValue) = await RegisterAndLoginAsync();

        var first = await _client.SendAsync(PostWithRefreshTokenCookie("/api/auth/refresh-token", refreshTokenCookieValue));
        var second = await _client.SendAsync(PostWithRefreshTokenCookie("/api/auth/refresh-token", refreshTokenCookieValue));

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _client.SendAsync(
            PostWithRefreshTokenCookie("/api/auth/refresh-token", ExtractCookie(first, "refreshToken")))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _client.SendAsync(
            PostWithRefreshTokenCookie("/api/auth/refresh-token", ExtractCookie(second, "refreshToken")))).StatusCode);
    }

    [Fact]
    public async Task Refresh_SameTokenPastTheReissueLimitWithinTheGracePeriod_Returns401AndRevokesAllActiveTokens()
    {
        var (_, _, refreshTokenCookieValue) = await RegisterAndLoginAsync();

        var sessions = new List<string>();
        for (var i = 0; i <= RefreshToken.MaxReissues; i++)
        {
            var response = await _client.SendAsync(PostWithRefreshTokenCookie("/api/auth/refresh-token", refreshTokenCookieValue));
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            sessions.Add(ExtractCookie(response, "refreshToken"));
        }

        var replay = await _client.SendAsync(PostWithRefreshTokenCookie("/api/auth/refresh-token", refreshTokenCookieValue));

        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);
        foreach (var session in sessions)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await _client.SendAsync(
                PostWithRefreshTokenCookie("/api/auth/refresh-token", session))).StatusCode);
        }
    }

    [Fact]
    public async Task Logout_TokenJustRotated_EndsTheSessionsItMovedTo()
    {
        var (_, _, refreshTokenCookieValue) = await RegisterAndLoginAsync();
        var refreshed = await _client.SendAsync(PostWithRefreshTokenCookie("/api/auth/refresh-token", refreshTokenCookieValue));
        var reissued = await _client.SendAsync(PostWithRefreshTokenCookie("/api/auth/refresh-token", refreshTokenCookieValue));

        var logoutResponse = await _client.SendAsync(PostWithRefreshTokenCookie("/api/auth/logout", refreshTokenCookieValue));

        Assert.Equal(HttpStatusCode.NoContent, logoutResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.SendAsync(
            PostWithRefreshTokenCookie("/api/auth/refresh-token", ExtractCookie(refreshed, "refreshToken")))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.SendAsync(
            PostWithRefreshTokenCookie("/api/auth/refresh-token", ExtractCookie(reissued, "refreshToken")))).StatusCode);
    }

    private async Task AgeRotationsPastTheGracePeriodAsync()
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().RefreshTokens
            .Where(t => t.RevokedAt != null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
    }

    [Fact]
    public async Task Refresh_UnknownToken_Returns401AndClearsCookie()
    {
        var response = await _client.SendAsync(PostWithRefreshTokenCookie("/api/auth/refresh-token", "not-a-real-token"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        AssertAuthCookiesCleared(response);
    }

    [Fact]
    public async Task Refresh_ServerError_Returns500AndKeepsTheSession()
    {
        var (_, _, refreshTokenCookieValue) = await RegisterAndLoginAsync();

        HttpResponseMessage failedResponse;
        await RenameTableAsync("refresh_tokens", "refresh_tokens_unavailable");
        try
        {
            failedResponse = await _client.SendAsync(PostWithRefreshTokenCookie("/api/auth/refresh-token", refreshTokenCookieValue));
        }
        finally
        {
            await RenameTableAsync("refresh_tokens_unavailable", "refresh_tokens");
        }

        Assert.Equal(HttpStatusCode.InternalServerError, failedResponse.StatusCode);
        Assert.False(failedResponse.Headers.Contains("Set-Cookie"));

        var retryResponse = await _client.SendAsync(PostWithRefreshTokenCookie("/api/auth/refresh-token", refreshTokenCookieValue));

        Assert.Equal(HttpStatusCode.NoContent, retryResponse.StatusCode);
    }

    private async Task RenameTableAsync(string from, string to)
    {
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>().Database;
#pragma warning disable EF1002 // Identifiers cannot be parameters; both are constants of this class
        await database.ExecuteSqlRawAsync($"ALTER TABLE {from} RENAME TO {to}");
#pragma warning restore EF1002
    }

    [Fact]
    public async Task Refresh_NoCookie_Returns401()
    {
        var response = await _client.PostAsync("/api/auth/refresh-token", content: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Logout_ValidToken_Returns204AndInvalidatesToken()
    {
        var (_, _, refreshTokenCookieValue) = await RegisterAndLoginAsync();

        var logoutResponse = await _client.SendAsync(PostWithRefreshTokenCookie("/api/auth/logout", refreshTokenCookieValue));

        Assert.Equal(HttpStatusCode.NoContent, logoutResponse.StatusCode);

        var expiredSetCookieHeader = logoutResponse.Headers.GetValues("Set-Cookie")
            .Single(h => h.StartsWith("refreshToken=", StringComparison.Ordinal));
        Assert.Contains("01 Jan 1970", expiredSetCookieHeader, StringComparison.OrdinalIgnoreCase);

        var refreshResponse = await _client.SendAsync(PostWithRefreshTokenCookie("/api/auth/refresh-token", refreshTokenCookieValue));

        Assert.Equal(HttpStatusCode.Unauthorized, refreshResponse.StatusCode);
    }

    [Fact]
    public async Task Logout_NoCookie_Returns204()
    {
        var response = await _client.PostAsync("/api/auth/logout", content: null);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task Me_ValidToken_Returns200WithCurrentUser()
    {
        var (userId, accessToken, _) = await RegisterAndLoginAsync();

        var response = await _client.SendAsync(AuthorizedGet("/api/auth/me", accessToken));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())?.Data;
        Assert.Equal(userId, body!.Id);
    }

    [Fact]
    public async Task Me_UserWithPlatformRoleAndOrganizationMembership_ReturnsEnrichedResponse()
    {
        var (userId, accessToken, _) = await RegisterAndLoginAsync();
        await factory.GrantPlatformAdminRoleAsync(userId);

        Guid organizationId;
        string organizationRoleSlug;
        using (var scope = factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var organizationRole = await context.Roles.SingleAsync(r => r.Slug == "organization_admin");
            var organization = TestEntities.New<Organization>(new { Name = "Member Org", CreatedBy = SentinelActors.System });
            context.Organizations.Add(organization);
            await context.SaveChangesAsync();

            context.OrganizationMembers.Add(OrganizationMember.Create(organization.Id, userId, organizationRole, SentinelActors.System));
            await context.SaveChangesAsync();

            organizationId = organization.Id;
            organizationRoleSlug = organizationRole.Slug;
        }

        var response = await _client.SendAsync(AuthorizedGet("/api/auth/me", accessToken));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())?.Data;
        Assert.Equal("platform_admin", body!.PlatformRole?.Slug);
        var organizationEntry = Assert.Single(body.Organizations);
        Assert.Equal(organizationId, organizationEntry.OrganizationId);
        Assert.Equal("Member Org", organizationEntry.OrganizationName);
        Assert.Equal(organizationRoleSlug, organizationEntry.RoleSlug);
    }

    [Fact]
    public async Task Me_NoToken_Returns401()
    {
        var response = await _client.GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Me_CookieOnly_Returns200WithCurrentUser()
    {
        var (userId, accessTokenCookieValue, _) = await RegisterAndLoginAsync();

        var response = await _client.SendAsync(WithCookies(HttpMethod.Get, "/api/auth/me", ("accessToken", accessTokenCookieValue)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())?.Data;
        Assert.Equal(userId, body!.Id);
    }

    [Fact]
    public async Task Me_BearerAndCookiePresent_BearerTakesPrecedence()
    {
        var (userId, accessTokenCookieValue, _) = await RegisterAndLoginAsync();

        var request = WithCookies(HttpMethod.Get, "/api/auth/me", ("accessToken", "not-a-real-token"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessTokenCookieValue);

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())?.Data;
        Assert.Equal(userId, body!.Id);
    }

    [Fact]
    public async Task Me_TokenWithoutSubClaim_Returns401()
    {
        var token = GenerateAccessTokenWithoutSubClaim();

        var response = await _client.SendAsync(AuthorizedGet("/api/auth/me", token));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Me_AfterDeactivateViaApi_Returns401Immediately()
    {
        var (userId, accessToken, _) = await RegisterAndLoginAsync();
        var (adminId, adminAccessToken, _) = await RegisterAndLoginAsync("admin@test.com", "0900000001");

        await _client.SendAsync(AuthorizedGet("/api/auth/me", accessToken));

        await factory.GrantPlatformAdminRoleAsync(adminId);

        var updateResponse = await _client.SendAsync(AuthorizedPatch($"/api/users/{userId}", adminAccessToken, new UpdateUserRequest
        {
            Phone = "0900000000",
            FullName = "Test User",
            IsActive = false
        }));
        Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);

        var response = await _client.SendAsync(AuthorizedGet("/api/auth/me", accessToken));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Me_AfterDirectDbChange_StaysValidUntilCacheExpires_ThenReturns401()
    {
        var (_, accessToken, _) = await RegisterAndLoginAsync();

        await _client.SendAsync(AuthorizedGet("/api/auth/me", accessToken));

        await DeactivateUserAsync("user@test.com");

        var stillCachedResponse = await _client.SendAsync(AuthorizedGet("/api/auth/me", accessToken));
        Assert.Equal(HttpStatusCode.OK, stillCachedResponse.StatusCode);

        var deadline = DateTime.UtcNow.AddSeconds(10);
        HttpResponseMessage afterExpiryResponse;
        do
        {
            await Task.Delay(TimeSpan.FromMilliseconds(250));
            afterExpiryResponse = await _client.SendAsync(AuthorizedGet("/api/auth/me", accessToken));
        } while (afterExpiryResponse.StatusCode != HttpStatusCode.Unauthorized && DateTime.UtcNow < deadline);

        Assert.Equal(HttpStatusCode.Unauthorized, afterExpiryResponse.StatusCode);
    }

    private static readonly byte[] PngBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52];
    private static readonly byte[] PdfBytes = "%PDF-1.7\n"u8.ToArray();

    private static MultipartFormDataContent AvatarForm(byte[] content, string contentType = "image/png", string fileName = "me.png")
    {
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return new MultipartFormDataContent { { file, "file", fileName } };
    }

    private static HttpRequestMessage AuthorizedRequest(HttpMethod method, string url, string accessToken, HttpContent? content = null)
    {
        var request = new HttpRequestMessage(method, url) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return request;
    }

    private async Task<UserResponse> UpdateMyAvatarAsync(string accessToken, string fileName = "me.png")
    {
        var response = await _client.SendAsync(
            AuthorizedRequest(HttpMethod.Put, "/api/auth/me/avatar", accessToken, AvatarForm(PngBytes, fileName: fileName)));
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

    [Fact]
    public async Task UpdateMyAvatar_UserWithoutAnyRole_StoresLinkedPlatformAssetAndReturnsAvatarUrl()
    {
        var (userId, accessToken, _) = await RegisterAndLoginAsync();

        var updated = await UpdateMyAvatarAsync(accessToken);

        Assert.Equal(userId, updated.Id);
        var row = Assert.Single(await GetAvatarRowsAsync(userId));
        Assert.Null(row.OrganizationId);
        Assert.Null(row.DeletedAt);
        Assert.Equal("image/png", row.MimeType);
        Assert.StartsWith($"test/users/{userId}/", row.StorageKey);
        Assert.True(factory.Storage.Files.ContainsKey(row.StorageKey));
        Assert.Equal($"https://storage.test/{row.StorageKey}", updated.AvatarUrl);

        var me = (await (await _client.SendAsync(AuthorizedGet("/api/auth/me", accessToken)))
            .Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())!.Data!;
        Assert.Equal(updated.AvatarUrl, me.AvatarUrl);
    }

    [Fact]
    public async Task UpdateMyAvatar_UserWithPlatformRoleAndOrganizationMembership_ReturnsSameEnrichedResponseAsMe()
    {
        var (userId, accessToken, _) = await RegisterAndLoginAsync();
        await factory.GrantPlatformAdminRoleAsync(userId);

        Guid organizationId;
        using (var scope = factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var organizationRole = await context.Roles.SingleAsync(r => r.Slug == "organization_admin");
            var organization = TestEntities.New<Organization>(new { Name = "Member Org", CreatedBy = SentinelActors.System });
            context.Organizations.Add(organization);
            await context.SaveChangesAsync();

            context.OrganizationMembers.Add(OrganizationMember.Create(organization.Id, userId, organizationRole, SentinelActors.System));
            await context.SaveChangesAsync();

            organizationId = organization.Id;
        }

        var updated = await UpdateMyAvatarAsync(accessToken);

        var me = (await (await _client.SendAsync(AuthorizedGet("/api/auth/me", accessToken)))
            .Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())!.Data!;
        Assert.Equal("platform_admin", updated.PlatformRole?.Slug);
        Assert.Equal(me.PlatformRole?.Id, updated.PlatformRole?.Id);
        var organizationEntry = Assert.Single(updated.Organizations);
        Assert.Equal(organizationId, organizationEntry.OrganizationId);
        Assert.Equal(me.Organizations, updated.Organizations);
        Assert.Equal(me.AvatarUrl, updated.AvatarUrl);
    }

    [Fact]
    public async Task UpdateMyAvatar_Replaced_SoftDeletesPreviousAssetAndDeletesItsFile()
    {
        var (userId, accessToken, _) = await RegisterAndLoginAsync();
        await UpdateMyAvatarAsync(accessToken);

        var updated = await UpdateMyAvatarAsync(accessToken, "new.png");

        var rows = await GetAvatarRowsAsync(userId);
        Assert.Equal(2, rows.Count);
        Assert.NotNull(rows[0].DeletedAt);
        Assert.Null(rows[1].DeletedAt);
        Assert.Equal("new.png", rows[1].FileName);
        Assert.False(factory.Storage.Files.ContainsKey(rows[0].StorageKey));
        Assert.True(factory.Storage.Files.ContainsKey(rows[1].StorageKey));
        Assert.Equal($"https://storage.test/{rows[1].StorageKey}", updated.AvatarUrl);
    }

    [Fact]
    public async Task UpdateMyAvatar_OnlyTouchesCallersOwnAvatar()
    {
        var (otherUserId, otherAccessToken, _) = await RegisterAndLoginAsync("other@test.com", "0900000001");
        await UpdateMyAvatarAsync(otherAccessToken);
        var (userId, accessToken, _) = await RegisterAndLoginAsync();

        await UpdateMyAvatarAsync(accessToken);
        var deleteResponse = await _client.SendAsync(AuthorizedRequest(HttpMethod.Delete, "/api/auth/me/avatar", accessToken));

        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);
        Assert.NotNull(Assert.Single(await GetAvatarRowsAsync(userId)).DeletedAt);
        Assert.Null(Assert.Single(await GetAvatarRowsAsync(otherUserId)).DeletedAt);
    }

    [Fact]
    public async Task UpdateMyAvatar_NoFile_Returns400()
    {
        var (_, accessToken, _) = await RegisterAndLoginAsync();

        var form = new MultipartFormDataContent { { new StringContent("x"), "unknownField" } };
        var response = await _client.SendAsync(AuthorizedRequest(HttpMethod.Put, "/api/auth/me/avatar", accessToken, form));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task UpdateMyAvatar_NotAnImage_Returns400AndStoresNothing()
    {
        var (userId, accessToken, _) = await RegisterAndLoginAsync();

        var response = await _client.SendAsync(AuthorizedRequest(
            HttpMethod.Put, "/api/auth/me/avatar", accessToken, AvatarForm(PdfBytes, "application/pdf", "cv.pdf")));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await GetAvatarRowsAsync(userId));
        Assert.Empty(factory.Storage.Files);
    }

    [Fact]
    public async Task UpdateMyAvatar_ContentNotMatchingDeclaredImageType_Returns400AndStoresNothing()
    {
        var (userId, accessToken, _) = await RegisterAndLoginAsync();

        var response = await _client.SendAsync(AuthorizedRequest(
            HttpMethod.Put, "/api/auth/me/avatar", accessToken, AvatarForm("not an image"u8.ToArray())));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await GetAvatarRowsAsync(userId));
        Assert.Empty(factory.Storage.Files);
    }

    [Fact]
    public async Task UpdateMyAvatar_JsonBody_Returns415()
    {
        var (_, accessToken, _) = await RegisterAndLoginAsync();

        var response = await _client.SendAsync(AuthorizedRequest(
            HttpMethod.Put, "/api/auth/me/avatar", accessToken, JsonContent.Create(new { file = "x" })));

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }

    [Fact]
    public async Task UpdateMyAvatar_WithoutAuthentication_Returns401()
    {
        var response = await _client.PutAsync("/api/auth/me/avatar", AvatarForm(PngBytes));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(factory.Storage.Files);
    }

    [Fact]
    public async Task DeleteMyAvatar_RemovesAvatarAndItsFile()
    {
        var (userId, accessToken, _) = await RegisterAndLoginAsync();
        await UpdateMyAvatarAsync(accessToken);

        var response = await _client.SendAsync(AuthorizedRequest(HttpMethod.Delete, "/api/auth/me/avatar", accessToken));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var row = Assert.Single(await GetAvatarRowsAsync(userId));
        Assert.NotNull(row.DeletedAt);
        Assert.Empty(factory.Storage.Files);
        var me = (await (await _client.SendAsync(AuthorizedGet("/api/auth/me", accessToken)))
            .Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())!.Data!;
        Assert.Null(me.AvatarUrl);
    }

    [Fact]
    public async Task DeleteMyAvatar_WithoutAvatar_Returns204()
    {
        var (_, accessToken, _) = await RegisterAndLoginAsync();

        var response = await _client.SendAsync(AuthorizedRequest(HttpMethod.Delete, "/api/auth/me/avatar", accessToken));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task DeleteMyAvatar_WithoutAuthentication_Returns401()
    {
        var response = await _client.DeleteAsync("/api/auth/me/avatar");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Login_ByPhoneInAnyFormat_Returns200()
    {
        await _client.PostAsJsonAsync("/api/auth/register", ValidRegisterRequest() with { Phone = "+84912345678" });

        var response = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest { Identifier = "091 234 5678", Password = Password });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>();
        Assert.Equal("0912345678", body!.Data!.Phone);
    }

    [Fact]
    public async Task Login_ByPhoneWrongPassword_Returns401()
    {
        await _client.PostAsJsonAsync("/api/auth/register", ValidRegisterRequest());

        var response = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest { Identifier = "0900000000", Password = "wrong-password" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Login_IdentifierNeitherEmailNorPhone_Returns400()
    {
        var response = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest
        {
            Identifier = "not-an-email",
            Password = Password
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Login_MissingIdentifier_Returns400WithIdentifierRequired()
    {
        var response = await _client.PostAsJsonAsync("/api/auth/login", new { password = Password });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync();
        Assert.Contains("Email or phone is required", json);
        Assert.DoesNotContain("missing required properties", json);
    }

    [Fact]
    public async Task Register_SamePhoneInInternationalFormat_Returns409()
    {
        await _client.PostAsJsonAsync("/api/auth/register", ValidRegisterRequest() with { Phone = "0912345678" });

        var response = await _client.PostAsJsonAsync("/api/auth/register", ValidRegisterRequest("other@test.com") with { Phone = "+84912345678" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task UpdateMe_FullName_RenamesOnlyTheCaller()
    {
        var (otherUserId, _, _) = await RegisterAndLoginAsync("other@test.com", "0900000001");
        var (userId, accessToken, _) = await RegisterAndLoginAsync();

        var response = await _client.SendAsync(AuthorizedPatch("/api/auth/me", accessToken, new { fullName = "New Name" }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var me = (await response.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())!.Data!;
        Assert.Equal((userId, "New Name"), (me.Id, me.FullName));
        Assert.Equal("user@test.com", me.Email);
        var meAgain = await _client.SendAsync(AuthorizedGet("/api/auth/me", accessToken));
        Assert.Equal("New Name", (await meAgain.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())!.Data!.FullName);

        using var scope = factory.Services.CreateScope();
        var other = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.AsNoTracking().SingleAsync(u => u.Id == otherUserId);
        Assert.Equal("Test User", other.FullName);
    }

    [Fact]
    public async Task UpdateMe_EmailInTheBody_IsIgnored()
    {
        var (_, accessToken, _) = await RegisterAndLoginAsync();

        var response = await _client.SendAsync(AuthorizedPatch("/api/auth/me", accessToken, new { email = "new@test.com" }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("user@test.com", (await response.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())!.Data!.Email);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public async Task UpdateMe_BlankFullName_Returns400(string? fullName)
    {
        var (_, accessToken, _) = await RegisterAndLoginAsync();

        var response = await _client.SendAsync(AuthorizedPatch("/api/auth/me", accessToken, new { fullName }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task UpdateMe_Anonymous_Returns401()
    {
        var response = await _client.PatchAsJsonAsync("/api/auth/me", new { fullName = "New Name" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
