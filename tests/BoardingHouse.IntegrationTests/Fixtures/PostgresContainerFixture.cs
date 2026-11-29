using BoardingHouse.Api.Common.CurrentUser;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Infrastructure.Persistence.Interceptors;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;

namespace BoardingHouse.IntegrationTests.Fixtures;

public class PostgresContainerFixture : IAsyncLifetime
{
    private TestDatabase _database = null!;

    public async Task InitializeAsync() => _database = await SharedTestInfrastructure.CreateDatabaseAsync();

    public Task DisposeAsync() => SharedTestInfrastructure.DropDatabaseAsync(_database);

    public AppDbContext CreateContext(params IInterceptor[] extraInterceptors)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(_database.ConnectionString)
            .AddInterceptors(new AuditableEntitySaveChangesInterceptor(
                new CurrentUserAccessor(),
                NullLogger<AuditableEntitySaveChangesInterceptor>.Instance))
            .AddInterceptors(extraInterceptors)
            .UseSnakeCaseNamingConvention()
            .Options;

        return new AppDbContext(options);
    }

    public async Task ResetAsync()
    {
        await using var context = CreateContext();
        await context.Database.ExecuteSqlRawAsync(SharedTestInfrastructure.TruncateAllTablesSql);
    }
}
