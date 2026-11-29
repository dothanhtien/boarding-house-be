using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using StackExchange.Redis;
using Testcontainers.PostgreSql;
using Testcontainers.Redis;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Infrastructure.Persistence.Seed;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Entities;
using BoardingHouse.Application.Services.Storage;
using BoardingHouse.Infrastructure.Services.PaymentGateways.MoMo;

namespace BoardingHouse.IntegrationTests.Fixtures;

public class PostgresApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17-alpine").Build();
    private readonly RedisContainer _redis = new RedisBuilder("redis:7-alpine").Build();

    public FakeStorageProvider Storage { get; } = new();
    public FakeMoMoApi MoMo { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("BackgroundJobs:Enabled", "false");
        builder.UseSetting("BackgroundJobs:DashboardEnabled", "true");

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IStorageProvider>();
            services.AddSingleton<IStorageProvider>(Storage);

            // Configures the named client only: AddHttpClient<IPaymentGateway, MoMoGateway> again would register a
            // second MoMo adapter
            services.AddHttpClient(MoMoGateway.HttpClientName).ConfigurePrimaryHttpMessageHandler(MoMo.CreateHandler);
        });

        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = _container.GetConnectionString(),
                ["ConnectionStrings:Redis"] = _redis.GetConnectionString(),
                ["Jwt:Secret"] = TestJwtOptions.Secret,
                ["Redis:UserCacheTtlSeconds"] = "1",
                ["Cors:AllowedOrigins:0"] = "https://allowed.example.com",
                ["Cloudinary:CloudName"] = "test-cloud",
                ["Cloudinary:ApiKey"] = "test-key",
                ["Cloudinary:ApiSecret"] = "test-secret",
                ["VnPay:PaymentUrl"] = "https://sandbox.vnpayment.vn/paymentv2/vpcpay.html",
                ["VnPay:ReturnUrl"] = "https://app.test/payments/vnpay-return",
                ["MoMo:BaseUrl"] = "https://test-payment.momo.vn",
                ["MoMo:RedirectUrl"] = "https://app.test/payments/momo-return",
                ["MoMo:IpnUrl"] = "https://api.test/api/payment-gateways/momo/ipn"
            });
        });
    }

    public async Task InitializeAsync()
    {
        await Task.WhenAll(_container.StartAsync(), _redis.StartAsync());

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(_container.GetConnectionString())
            .UseSnakeCaseNamingConvention()
            .Options;
        await using (var context = new AppDbContext(options))
        {
            await context.Database.MigrateAsync();
        }
    }

    public async Task ResetAsync()
    {
        using var scope = Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await context.Database.ExecuteSqlRawAsync(
            """
            TRUNCATE TABLE
                users, refresh_tokens,
                roles, permissions, user_roles, role_permissions,
                organizations, organization_settings,
                properties, rooms, room_amenities, room_assets, room_asset_condition_histories,
                room_asset_condition_history_media,
                utility_services, utility_readings,
                leases, lease_tenants, lease_status_histories, lease_utility_services,
                invoices, invoice_items, invoice_status_histories, invoice_number_sequences,
                invoice_generation_runs,
                payments, payment_transactions, organization_payment_gateways, organization_payment_gateway_credential_histories,
                media_assets,
                tenant_profiles
            CASCADE
            """);

        Storage.Files.Clear();
        Storage.FailOnDelete = false;
        MoMo.Reset();

        var redisOptions = ConfigurationOptions.Parse(_redis.GetConnectionString());
        redisOptions.AllowAdmin = true;

        await using var connection = await ConnectionMultiplexer.ConnectAsync(redisOptions);
        await connection.GetServer(connection.GetEndPoints().Single()).FlushDatabaseAsync();
    }

    public async Task GrantPlatformAdminRoleAsync(Guid userId)
    {
        using var scope = Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        await RbacSeeder.SeedAsync(context);

        var role = await context.Roles.SingleAsync(r => r.Slug == "platform_admin");

        context.UserRoles.Add(new UserRole
        {
            UserId = userId,
            RoleId = role.Id,
            CreatedBy = SentinelActors.System
        });

        await context.SaveChangesAsync();
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await Task.WhenAll(_container.DisposeAsync().AsTask(), _redis.DisposeAsync().AsTask());
        await base.DisposeAsync();
    }
}
