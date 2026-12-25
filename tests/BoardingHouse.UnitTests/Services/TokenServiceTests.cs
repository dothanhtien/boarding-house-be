using BoardingHouse.UnitTests.Fixtures;
using System.IdentityModel.Tokens.Jwt;
using Microsoft.Extensions.Configuration;
using BoardingHouse.Application.Services;
using BoardingHouse.Infrastructure.Services;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;

namespace BoardingHouse.UnitTests.Services;

public class TokenServiceTests
{
    private static TokenService CreateService()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Secret"] = "this-is-a-test-secret-at-least-32-chars-long",
                ["Jwt:Issuer"] = "BoardingHouse.Api",
                ["Jwt:Audience"] = "BoardingHouse.Client",
                ["Jwt:AccessTokenExpirationMinutes"] = "15"
            })
            .Build();

        return new TokenService(configuration);
    }

    [Fact]
    public void GenerateAccessToken_ReturnsDecodableJwt_WithSubClaimEqualToUserId()
    {
        var service = CreateService();
        var user = TestEntities.New<User>(new { Email = "user@test.com", PasswordHash = "hashed-password", FullName = "Test User", CreatedBy = SentinelActors.System });

        var (token, expiresAt) = service.GenerateAccessToken(user);
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(token);

        Assert.Equal(user.Id.ToString(), jwt.Subject);
        Assert.Equal(jwt.ValidTo, expiresAt.UtcDateTime, TimeSpan.FromSeconds(1));
    }

    [Fact]
    public void HashToken_SameInput_AlwaysReturnsSameOutput()
    {
        var service = CreateService();

        var hash1 = service.HashToken("some-refresh-token");
        var hash2 = service.HashToken("some-refresh-token");

        Assert.Equal(hash1, hash2);
    }

    [Fact]
    public void HashToken_DifferentInput_ReturnsDifferentOutput()
    {
        var service = CreateService();

        var hash1 = service.HashToken("token-a");
        var hash2 = service.HashToken("token-b");

        Assert.NotEqual(hash1, hash2);
    }

    [Fact]
    public void GenerateAccessToken_UserWithoutEmail_OmitsEmailClaim()
    {
        var service = CreateService();
        var user = TestEntities.New<User>(new { Phone = "0912345678", PasswordHash = "hashed-password", FullName = "Tenant", CreatedBy = SentinelActors.System });

        var (token, _) = service.GenerateAccessToken(user);
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(token);

        Assert.Equal(user.Id.ToString(), jwt.Subject);
        Assert.DoesNotContain(jwt.Claims, c => c.Type == JwtRegisteredClaimNames.Email);
    }

    [Theory]
    [InlineData(null, 0L)]
    [InlineData(1_700_000_000_123L, 1_700_000_000_123L)]
    public void GenerateAccessToken_CarriesThePasswordVersion(long? changedAtMs, long expected)
    {
        var service = CreateService();
        DateTimeOffset? changedAt = changedAtMs is { } ms ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : null;
        var user = TestEntities.New<User>(new { Email = "user@test.com", PasswordHash = "hashed-password", FullName = "Test User", PasswordChangedAt = changedAt, CreatedBy = SentinelActors.System });

        var (token, _) = service.GenerateAccessToken(user);
        var version = new JwtSecurityTokenHandler().ReadJwtToken(token).Claims.Single(c => c.Type == AuthClaims.PasswordVersion).Value;

        Assert.Equal(expected.ToString(System.Globalization.CultureInfo.InvariantCulture), version);
    }
}
