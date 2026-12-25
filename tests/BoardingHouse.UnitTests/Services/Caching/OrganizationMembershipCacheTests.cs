using System.Text;
using BoardingHouse.Infrastructure.Services.Caching;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace BoardingHouse.UnitTests.Services.Caching;

public class OrganizationMembershipCacheTests
{
    private readonly Mock<IDistributedCache> _cache = new();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly OrganizationMembershipCache _sut;
    private byte[]? _stored;

    public OrganizationMembershipCacheTests()
    {
        _cache
            .Setup(c => c.GetAsync(Key, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _stored);
        _cache
            .Setup(c => c.SetAsync(
                Key, It.IsAny<byte[]>(), It.IsAny<DistributedCacheEntryOptions>(), It.IsAny<CancellationToken>()))
            .Callback((string _, byte[] value, DistributedCacheEntryOptions _, CancellationToken _) => _stored = value)
            .Returns(Task.CompletedTask);
        _cache
            .Setup(c => c.RemoveAsync(Key, It.IsAny<CancellationToken>()))
            .Callback(() => _stored = null)
            .Returns(Task.CompletedTask);

        _sut = new OrganizationMembershipCache(
            _cache.Object, new ConfigurationBuilder().Build(), NullLogger<OrganizationMembershipCache>.Instance);
    }

    private string Key => $"org-memberships:{_userId}";

    private void SetupRemoveFails() =>
        _cache
            .Setup(c => c.RemoveAsync(Key, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("redis unavailable"));

    private void SetupSetFails() =>
        _cache
            .Setup(c => c.SetAsync(
                Key, It.IsAny<byte[]>(), It.IsAny<DistributedCacheEntryOptions>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("redis unavailable"));

    [Fact]
    public async Task SetAsync_ThenGetAsync_RoundTripsMemberships()
    {
        List<(Guid, Guid)> memberships = [(Guid.NewGuid(), Guid.NewGuid()), (Guid.NewGuid(), Guid.NewGuid())];

        await _sut.SetAsync(_userId, memberships);

        Assert.Equal(memberships, await _sut.GetAsync(_userId));
    }

    [Fact]
    public async Task GetAsync_CacheMiss_ReturnsNull()
    {
        Assert.Null(await _sut.GetAsync(_userId));
    }

    [Theory]
    [InlineData("{ not-valid-json")]
    [InlineData("null")]
    [InlineData("[null]")]
    [InlineData("""[["8f7f0c52-7a55-4c4e-9d5e-0a3f5f0d8a11"]]""")]
    public async Task GetAsync_MalformedEntry_ReturnsNullAndEvictsIt(string payload)
    {
        _stored = Encoding.UTF8.GetBytes(payload);

        Assert.Null(await _sut.GetAsync(_userId));
        Assert.Null(_stored);
    }

    [Fact]
    public async Task GetAsync_MalformedEntryThatCannotBeRemoved_ReturnsNull()
    {
        _stored = "{ not-valid-json"u8.ToArray();
        SetupRemoveFails();

        Assert.Null(await _sut.GetAsync(_userId));
    }

    [Fact]
    public async Task RedisUnavailable_NothingThrows()
    {
        _cache
            .Setup(c => c.GetAsync(Key, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("redis unavailable"));
        SetupSetFails();
        SetupRemoveFails();

        await _sut.SetAsync(_userId, [(Guid.NewGuid(), Guid.NewGuid())]);
        Assert.Null(await _sut.GetAsync(_userId));
        await _sut.InvalidateAsync(_userId);
    }

    // A removed member must not keep its access until the entry expires
    [Fact]
    public async Task InvalidateAsync_RemoveFails_TheOldMembershipsAreNoLongerRead()
    {
        await _sut.SetAsync(_userId, [(Guid.NewGuid(), Guid.NewGuid())]);
        SetupRemoveFails();

        await _sut.InvalidateAsync(_userId);

        Assert.Null(await _sut.GetAsync(_userId));
    }

    [Fact]
    public async Task InvalidateAsync_ReadThatStartedBeforeCachesTheOldMemberships_RemovesThemAgain()
    {
        await _sut.InvalidateAsync(_userId);
        var removedAgain = new TaskCompletionSource();
        _cache
            .Setup(c => c.RemoveAsync(Key, It.IsAny<CancellationToken>()))
            .Callback(() =>
            {
                _stored = null;
                removedAgain.TrySetResult();
            })
            .Returns(Task.CompletedTask);

        await _sut.SetAsync(_userId, [(Guid.NewGuid(), Guid.NewGuid())]);
        await removedAgain.Task.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Null(await _sut.GetAsync(_userId));
    }
}
