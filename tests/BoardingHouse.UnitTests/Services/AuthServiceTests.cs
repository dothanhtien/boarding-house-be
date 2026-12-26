using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;
using BoardingHouse.UnitTests.Fixtures;
using BoardingHouse.Application.DTOs.Auth;
using BoardingHouse.Application.DTOs.Users;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services;
using BoardingHouse.Application.Services.Authentication;
using BoardingHouse.Application.Services.Caching;
using BoardingHouse.Application.Services.EmailVerification;
using BoardingHouse.Domain.Messaging;
using BoardingHouse.Infrastructure.Services.Security;

namespace BoardingHouse.UnitTests.Services;

public class AuthServiceTests
{
    private readonly Mock<IUserRepository> _userRepository = new();
    private readonly Mock<IRefreshTokenRepository> _refreshTokenRepository = new();
    private readonly Mock<ITokenService> _tokenService = new();
    private readonly Mock<IUnitOfWork> _unitOfWork = new();
    private readonly Mock<IUserQueries> _userQueries = new();
    private readonly Mock<IEmailVerificationService> _emailVerification = new();
    private readonly Mock<IOptions<AuthOptions>> _authOptions = new();
    private AuthOptions _auth = new() { RequireEmailVerification = false };
    private readonly Dictionary<Guid, User> _users = [];
    private static readonly BcryptPasswordHasher Hasher = new(workFactor: 4);
    private readonly AuthService _authService;

    public AuthServiceTests()
    {
        _tokenService.SetupGet(t => t.RefreshTokenLifetime).Returns(TimeSpan.FromDays(7));
        _authOptions.SetupGet(o => o.Value).Returns(() => _auth);
        _userQueries
            .Setup(q => q.GetAsync(It.IsAny<Guid>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, DateOnly _, CancellationToken _) => _users.TryGetValue(id, out var user) ? ResponseOf(user) : null);
        _userRepository
            .Setup(r => r.AddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()))
            .Callback<User, CancellationToken>((user, _) => _users[user.Id] = user);
        _userRepository
            .Setup(r => r.GetByIdForUpdateAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) => _users.GetValueOrDefault(id));
        // Like UnitOfWork: run the operation, then save
        _unitOfWork
            .Setup(u => u.ExecuteInTransactionAsync(
                It.IsAny<Func<CancellationToken, Task<AuthTokens>>>(), It.IsAny<CancellationToken>()))
            .Returns(async (Func<CancellationToken, Task<AuthTokens>> operation, CancellationToken ct) =>
            {
                var result = await operation(ct);
                await _unitOfWork.Object.SaveChangesAsync(ct);
                return result;
            });

        _unitOfWork
            .Setup(u => u.ExecuteInTransactionAsync(
                It.IsAny<Func<CancellationToken, Task<(AuthTokens?, string?)>>>(), It.IsAny<CancellationToken>()))
            .Returns(async (Func<CancellationToken, Task<(AuthTokens?, string?)>> operation, CancellationToken ct) =>
            {
                var result = await operation(ct);
                await _unitOfWork.Object.SaveChangesAsync(ct);
                return result;
            });

        _unitOfWork
            .Setup(u => u.ExecuteInTransactionAsync(
                It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns(async (Func<CancellationToken, Task<bool>> operation, CancellationToken ct) =>
            {
                var result = await operation(ct);
                await _unitOfWork.Object.SaveChangesAsync(ct);
                return result;
            });

        _authService = new AuthService(
            _userRepository.Object,
            _refreshTokenRepository.Object,
            _userQueries.Object,
            _unitOfWork.Object,
            _tokenService.Object,
            Hasher,
            _emailVerification.Object,
            new LoginThrottle(
                new InMemoryAttemptLimiter(),
                _authOptions.Object),
            new Mock<IUserCache>().Object,
            _authOptions.Object,
            NullLogger<AuthService>.Instance);
    }

    private static UserResponse ResponseOf(User user) => new()
    {
        Id = user.Id,
        Email = user.Email,
        Phone = user.Phone,
        FullName = user.FullName,
        IsActive = user.IsActive,
        CreatedAt = user.CreatedAt
    };

    [Fact]
    public async Task GetCurrentUserAsync_UserNotFound_ThrowsAppUnauthorizedException()
    {
        await Assert.ThrowsAsync<AppUnauthorizedException>(() => _authService.GetCurrentUserAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task LoginAsync_UserReleasedWhileLoggingIn_ThrowsAppUnauthorizedException_AndIssuesNoToken()
    {
        var user = TestEntities.New<User>(new { Phone = "0901234567", PasswordHash = Hasher.Hash("password1"), FullName = "Test User", CreatedBy = SentinelActors.System });
        _userRepository.Setup(r => r.GetByPhoneAsync("0901234567", It.IsAny<CancellationToken>())).ReturnsAsync(user);

        var request = new LoginRequest { Identifier = "0901234567", Password = "password1" };

        await Assert.ThrowsAsync<AppUnauthorizedException>(() => _authService.LoginAsync(request, "127.0.0.1", "test-agent"));
        _refreshTokenRepository.Verify(r => r.AddAsync(It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Null(user.LastLoginAt);
    }

    private User NewStoredUser()
    {
        var user = TestEntities.New<User>(new { Email = "user@test.com", PasswordHash = "hashed-password", FullName = "Test User", IsActive = true, CreatedBy = SentinelActors.System });
        _users[user.Id] = user;
        return user;
    }

    private void SetupRefreshToken(string hash, RefreshToken token)
    {
        _refreshTokenRepository
            .Setup(r => r.GetUserIdByTokenHashAsync(hash, It.IsAny<CancellationToken>()))
            .ReturnsAsync(token.UserId);
        _refreshTokenRepository
            .Setup(r => r.GetByTokenHashForUpdateAsync(hash, It.IsAny<CancellationToken>()))
            .ReturnsAsync(token);
    }

    [Theory]
    [InlineData(RevokedReason.Logout)]
    [InlineData(RevokedReason.PasswordChanged)]
    [InlineData(RevokedReason.AccountDeactivated)]
    public async Task RefreshTokenAsync_TokenEndedOnPurpose_ThrowsAppUnauthorizedException_AndKeepsTheOtherSessions(RevokedReason reason)
    {
        var user = NewStoredUser();
        var revokedToken = TestRefreshTokens.New(user.Id, "revoked-hash", revokedAt: DateTimeOffset.UtcNow.AddMinutes(-1), revokedReason: reason);

        _tokenService.Setup(t => t.HashToken("old-token")).Returns("revoked-hash");
        SetupRefreshToken("revoked-hash", revokedToken);

        await Assert.ThrowsAsync<AppUnauthorizedException>(() => _authService.RefreshTokenAsync("old-token", null, null));

        _refreshTokenRepository.Verify(r => r.GetActiveByUserIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RefreshTokenAsync_InactiveUser_ThrowsAppUnauthorizedException()
    {
        var user = NewStoredUser();
        user.SetActive(false, DateTimeOffset.UtcNow);
        var token = TestRefreshTokens.New(user.Id, "token-hash");

        _tokenService.Setup(t => t.HashToken("token")).Returns("token-hash");
        SetupRefreshToken("token-hash", token);

        await Assert.ThrowsAsync<AppUnauthorizedException>(() => _authService.RefreshTokenAsync("token", null, null));
        Assert.False(token.IsRevoked);
    }

    [Fact]
    public async Task RefreshTokenAsync_Expired_ThrowsAppUnauthorizedException()
    {
        var user = NewStoredUser();
        var token = TestRefreshTokens.New(user.Id, "expired-hash", expiresAt: DateTimeOffset.UtcNow.AddDays(-1));

        _tokenService.Setup(t => t.HashToken("expired-token")).Returns("expired-hash");
        SetupRefreshToken("expired-hash", token);

        await Assert.ThrowsAsync<AppUnauthorizedException>(() => _authService.RefreshTokenAsync("expired-token", null, null));
        _refreshTokenRepository.Verify(r => r.AddAsync(It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RefreshTokenAsync_Valid_RevokesOldToken_AndReturnsNewTokens()
    {
        var user = NewStoredUser();
        var oldToken = TestRefreshTokens.New(user.Id, "old-hash");

        var accessTokenExpiresAt = DateTimeOffset.UtcNow.AddMinutes(15);
        _tokenService.Setup(t => t.HashToken("old-token")).Returns("old-hash");
        _tokenService.Setup(t => t.HashToken("new-token")).Returns("new-hash");
        _tokenService.Setup(t => t.GenerateRefreshToken()).Returns("new-token");
        _tokenService.Setup(t => t.GenerateAccessToken(user)).Returns(("new-access-token", accessTokenExpiresAt));
        SetupRefreshToken("old-hash", oldToken);

        var beforeCall = DateTimeOffset.UtcNow;
        var response = await _authService.RefreshTokenAsync("old-token", null, null);

        Assert.Equal("new-access-token", response.AccessToken);
        Assert.Equal(accessTokenExpiresAt, response.AccessTokenExpiresAt);
        Assert.Equal("new-token", response.RefreshToken);
        Assert.InRange(response.RefreshTokenExpiresAt, beforeCall.AddDays(7).AddSeconds(-5), beforeCall.AddDays(7).AddSeconds(5));
        Assert.NotNull(oldToken.RevokedAt);
        Assert.Equal(RevokedReason.Rotation, oldToken.RevokedReason);
        _userRepository.Verify(r => r.GetByIdForUpdateAsync(user.Id, It.IsAny<CancellationToken>()), Times.Once);
        _refreshTokenRepository.Verify(r => r.AddAsync(
            It.Is<RefreshToken>(t => t.TokenHash == "new-hash"),
            It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(RevokedReason.Logout)]
    [InlineData(RevokedReason.PasswordChanged)]
    [InlineData(RevokedReason.PasswordReset)]
    [InlineData(RevokedReason.Suspicious)]
    [InlineData(RevokedReason.AccountDeactivated)]
    public async Task RefreshTokenAsync_RotatedTokenSentAgainWithinTheGracePeriod_ReplacementEndedOnPurpose_KeepsTheOtherSessions(
        RevokedReason reason)
    {
        var user = NewStoredUser();
        var oldToken = TestRefreshTokens.New(user.Id, "old-hash");
        var replacement = oldToken.RotateTo("replacement-hash", DateTimeOffset.UtcNow.AddDays(7), null, null, DateTimeOffset.UtcNow);
        replacement.Revoke(reason, DateTimeOffset.UtcNow);

        _tokenService.Setup(t => t.HashToken("old-token")).Returns("old-hash");
        SetupRefreshToken("old-hash", oldToken);
        _refreshTokenRepository
            .Setup(r => r.GetByIdAsync(replacement.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(replacement);

        await Assert.ThrowsAsync<AppUnauthorizedException>(() => _authService.RefreshTokenAsync("old-token", null, null));

        _refreshTokenRepository.Verify(r => r.GetActiveByUserIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        _refreshTokenRepository.Verify(r => r.AddAsync(It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RefreshTokenAsync_RotatedTokenSentAgainWithinTheGracePeriod_ReplacementRotatedToo_RevokesActiveChain()
    {
        var user = NewStoredUser();
        var oldToken = TestRefreshTokens.New(user.Id, "old-hash");
        var replacement = oldToken.RotateTo("replacement-hash", DateTimeOffset.UtcNow.AddDays(7), null, null, DateTimeOffset.UtcNow);
        replacement.RotateTo("next-hash", DateTimeOffset.UtcNow.AddDays(7), null, null, DateTimeOffset.UtcNow);
        var otherActiveToken = TestRefreshTokens.New(user.Id, "other-active-hash");

        _tokenService.Setup(t => t.HashToken("old-token")).Returns("old-hash");
        SetupRefreshToken("old-hash", oldToken);
        _refreshTokenRepository
            .Setup(r => r.GetByIdAsync(replacement.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(replacement);
        _refreshTokenRepository
            .Setup(r => r.GetActiveByUserIdAsync(user.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync([otherActiveToken]);

        await Assert.ThrowsAsync<AppUnauthorizedException>(() => _authService.RefreshTokenAsync("old-token", null, null));

        Assert.Equal(RevokedReason.Suspicious, otherActiveToken.RevokedReason);
        _refreshTokenRepository.Verify(r => r.AddAsync(It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task LoginAsync_RightPasswordThenTheRequestFails_DoesNotCountAsAFailure()
    {
        _auth = new AuthOptions { RequireEmailVerification = false, LoginLimits = new LoginLimits { FailuresPerIdentifierFromIp = 1 } };
        var user = TestEntities.New<User>(new { Email = "user@test.com", PasswordHash = Hasher.Hash("password1"), FullName = "Test User", IsActive = true, CreatedBy = SentinelActors.System });
        _users[user.Id] = user;
        _userRepository.Setup(r => r.GetByEmailAsync("user@test.com", It.IsAny<CancellationToken>())).ReturnsAsync(user);
        _tokenService.Setup(t => t.GenerateAccessToken(It.IsAny<User>())).Returns(("access-token", DateTimeOffset.UtcNow.AddMinutes(15)));
        _tokenService.Setup(t => t.GenerateRefreshToken()).Returns("refresh-token");
        _refreshTokenRepository
            .Setup(r => r.AddAsync(It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException());
        var request = new LoginRequest { Identifier = "user@test.com", Password = "password1" };

        await Assert.ThrowsAsync<OperationCanceledException>(() => _authService.LoginAsync(request, "127.0.0.1", null));

        await Assert.ThrowsAsync<OperationCanceledException>(() => _authService.LoginAsync(request, "127.0.0.1", null));
    }

    [Fact]
    public async Task ChangePasswordAsync_RightPasswordThenTheRequestFails_DoesNotCountAsAFailure()
    {
        _auth = new AuthOptions { RequireEmailVerification = false, LoginLimits = new LoginLimits { FailuresPerIdentifierFromIp = 1 } };
        var user = TestEntities.New<User>(new { Email = "user@test.com", PasswordHash = Hasher.Hash("password1"), FullName = "Test User", IsActive = true, CreatedBy = SentinelActors.System });
        _users[user.Id] = user;
        _tokenService.Setup(t => t.GenerateAccessToken(It.IsAny<User>())).Returns(("access-token", DateTimeOffset.UtcNow.AddMinutes(15)));
        _tokenService.Setup(t => t.GenerateRefreshToken()).Returns("refresh-token");
        _refreshTokenRepository
            .Setup(r => r.AddAsync(It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException());
        var request = new ChangePasswordRequest { CurrentPassword = "password1", NewPassword = "password2", NewPasswordConfirmation = "password2" };

        await Assert.ThrowsAsync<OperationCanceledException>(() => _authService.ChangePasswordAsync(user.Id, request, "127.0.0.1", null));

        Assert.Equal(
            AuthService.WrongCurrentPasswordMessage,
            (await Assert.ThrowsAsync<AppValidationException>(() => _authService.ChangePasswordAsync(
                user.Id, request with { CurrentPassword = "wrong-password" }, "127.0.0.1", null))).Message);
    }

    [Fact]
    public async Task ChangePasswordAsync_UserDeactivatedAfterTheJwtCheck_ThrowsAppUnauthorizedException_AndIssuesNoToken()
    {
        var passwordHash = Hasher.Hash("password1");
        var user = TestEntities.New<User>(new { Email = "user@test.com", PasswordHash = passwordHash, FullName = "Test User", IsActive = false, CreatedBy = SentinelActors.System });
        _users[user.Id] = user;
        var request = new ChangePasswordRequest { CurrentPassword = "password1", NewPassword = "password2", NewPasswordConfirmation = "password2" };

        await Assert.ThrowsAsync<AppUnauthorizedException>(() => _authService.ChangePasswordAsync(user.Id, request, "127.0.0.1", null));

        Assert.Equal(passwordHash, user.PasswordHash);
        _refreshTokenRepository.Verify(r => r.AddAsync(It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task LoginAsync_PasswordChangedOrUserDeactivatedAfterTheCheck_ThrowsAppUnauthorizedException_AndIssuesNoToken(
        bool passwordChanged, bool deactivated)
    {
        var seen = TestEntities.New<User>(new { Email = "user@test.com", PasswordHash = Hasher.Hash("password1"), FullName = "Test User", IsActive = true, CreatedBy = SentinelActors.System });
        var locked = TestEntities.New<User>(new
        {
            Id = seen.Id,
            Email = "user@test.com",
            PasswordHash = passwordChanged ? Hasher.Hash("password2") : seen.PasswordHash,
            FullName = "Test User",
            IsActive = !deactivated,
            CreatedBy = SentinelActors.System
        });
        _users[locked.Id] = locked;
        _userRepository.Setup(r => r.GetByEmailAsync("user@test.com", It.IsAny<CancellationToken>())).ReturnsAsync(seen);

        var request = new LoginRequest { Identifier = "user@test.com", Password = "password1" };

        await Assert.ThrowsAsync<AppUnauthorizedException>(() => _authService.LoginAsync(request, "127.0.0.1", "test-agent"));
        _refreshTokenRepository.Verify(r => r.AddAsync(It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Null(locked.LastLoginAt);
    }

    [Fact]
    public async Task LogoutAsync_RevokesToken_ByHash_UnderTheUserLock()
    {
        var user = NewStoredUser();
        var token = TestRefreshTokens.New(user.Id, "logout-hash");
        _tokenService.Setup(t => t.HashToken("logout-token")).Returns("logout-hash");
        SetupRefreshToken("logout-hash", token);

        await _authService.LogoutAsync("logout-token");

        Assert.NotNull(token.RevokedAt);
        Assert.Equal(RevokedReason.Logout, token.RevokedReason);
        _userRepository.Verify(r => r.GetByIdForUpdateAsync(user.Id, It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task LogoutAsync_TokenRotatedBeforeTheGracePeriod_LeavesItsReplacement()
    {
        var user = NewStoredUser();
        var token = TestRefreshTokens.New(user.Id, "logout-hash");
        var rotatedAt = DateTimeOffset.UtcNow - _auth.RefreshTokenReuseGracePeriod - TimeSpan.FromSeconds(1);
        var replacement = token.RotateTo("replacement-hash", rotatedAt.AddDays(7), null, null, rotatedAt);
        _tokenService.Setup(t => t.HashToken("logout-token")).Returns("logout-hash");
        SetupRefreshToken("logout-hash", token);
        _refreshTokenRepository
            .Setup(r => r.GetActiveSuccessorsAsync(token, It.IsAny<CancellationToken>()))
            .ReturnsAsync([replacement]);

        await _authService.LogoutAsync("logout-token");

        Assert.False(replacement.IsRevoked);
    }

    [Fact]
    public async Task LogoutAsync_TokenNotFound_DoesNotThrow()
    {
        _tokenService.Setup(t => t.HashToken("unknown")).Returns("unknown-hash");
        _refreshTokenRepository
            .Setup(r => r.GetUserIdByTokenHashAsync("unknown-hash", It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid?)null);

        await _authService.LogoutAsync("unknown");
        _unitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RegisterAsync_EmailVerificationRequired_StagesTheLinkBeforeTheSaveAndQueuesItAfter()
    {
        _auth = new AuthOptions { RequireEmailVerification = true };
        var order = new List<string>();
        _emailVerification
            .Setup(s => s.StageAsync(It.IsAny<User>(), MessageKind.EmailVerification, It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("stage"))
            .ReturnsAsync((User u, MessageKind kind, CancellationToken _) => new VerificationEmail(u.Id, u.Email!, "token", kind));
        _unitOfWork.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).Callback(() => order.Add("save")).ReturnsAsync(1);
        _emailVerification
            .Setup(s => s.QueueAfterRegistrationAsync(It.IsAny<VerificationEmail>(), "203.0.113.7", It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("queue"));

        await _authService.RegisterAsync(new RegisterRequest
        {
            Email = "new@test.com",
            Password = "password",
            PasswordConfirmation = "password",
            FullName = "Test User"
        }, "203.0.113.7");

        Assert.Equal(["stage", "save", "queue"], order);
        _userRepository.Verify(r => r.AddAsync(
            It.Is<User>(u => u.EmailVerificationRequired && u.IsAwaitingEmailVerification), It.IsAny<CancellationToken>()));
    }

    [Fact]
    public async Task RegisterAsync_ClientHangsUp_StillQueuesTheLink()
    {
        _auth = new AuthOptions { RequireEmailVerification = true };
        _emailVerification
            .Setup(s => s.StageAsync(It.IsAny<User>(), MessageKind.EmailVerification, It.IsAny<CancellationToken>()))
            .ReturnsAsync((User u, MessageKind kind, CancellationToken _) => new VerificationEmail(u.Id, u.Email!, "token", kind));
        using var request = new CancellationTokenSource();

        await _authService.RegisterAsync(new RegisterRequest
        {
            Email = "new@test.com",
            Password = "password",
            PasswordConfirmation = "password",
            FullName = "Test User"
        }, null, request.Token);

        _emailVerification.Verify(s => s.QueueAfterRegistrationAsync(
            It.IsAny<VerificationEmail>(), null, CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task RegisterAsync_VerificationNotRequired_SendsNothing()
    {
        await _authService.RegisterAsync(new RegisterRequest
        {
            Email = "new@test.com",
            Password = "password",
            PasswordConfirmation = "password",
            FullName = "Test User"
        }, null);

        _emailVerification.VerifyNoOtherCalls();
    }
}
