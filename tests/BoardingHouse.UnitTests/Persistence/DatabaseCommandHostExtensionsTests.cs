using BoardingHouse.Infrastructure.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace BoardingHouse.UnitTests.Persistence;

public class DatabaseCommandHostExtensionsTests
{
    // HostBuilder without CreateDefaultBuilder: no environment variables, so a developer's ADMIN_EMAIL cannot leak in.
    private static IHost BuildHost(Dictionary<string, string?>? settings = null) =>
        new HostBuilder()
            .ConfigureAppConfiguration(config => config.AddInMemoryCollection(settings ?? []))
            .Build();

    [Fact]
    public async Task TryRunCliCommandAsync_NoCommand_ReturnsFalse()
    {
        using var host = BuildHost();

        Assert.False(await host.TryRunCliCommandAsync(["--urls", "http://+:8080"]));
    }

    [Theory]
    [InlineData(null, "password123")]
    [InlineData("admin@test.com", null)]
    [InlineData("  ", "password123")]
    [InlineData("admin@test.com", "  ")]
    public async Task TryRunCliCommandAsync_SeedAdminWithoutCredentials_Throws(string? email, string? password)
    {
        using var host = BuildHost(new() { ["ADMIN_EMAIL"] = email, ["ADMIN_PASSWORD"] = password });

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => host.TryRunCliCommandAsync(["--seed-admin"]));
        Assert.Contains("ADMIN_EMAIL and ADMIN_PASSWORD", exception.Message);
    }
}
