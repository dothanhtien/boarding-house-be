using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Infrastructure.Persistence.Seed;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Application.Services.BackgroundJobs;
using BoardingHouse.Application.Services.Email;
using BoardingHouse.Application.Services.MeterReadings;
using BoardingHouse.Application.Services.Security;
using BoardingHouse.Application.Services.Storage;
using BoardingHouse.Infrastructure.Services.PaymentGateways.MoMo;
using BoardingHouse.Infrastructure.Services.Security;

namespace BoardingHouse.IntegrationTests.Fixtures;

public class PostgresApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string PortalBaseUrl = "https://app.test";
    public const string PasswordResetLinkUrl = "https://app.test/reset-password";

    // Building a host runs Program.Main, which swaps the static Serilog logger;
    // hosts of test classes running in parallel are built one at a time.
    private static readonly SemaphoreSlim HostBuildLock = new(1, 1);

    private TestDatabase? _database;
    private TestRedisDatabase? _redis;

    public FakeStorageProvider Storage { get; } = new();
    public FakeMoMoApi MoMo { get; } = new();
    public FakeEmailSender Email { get; } = new();
    public FakeBackgroundJobQueue BackgroundJobs { get; } = new();
    public FakeMeterReadingRecognizer MeterReadings { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("BackgroundJobs:Enabled", "false");
        builder.UseSetting("BackgroundJobs:DashboardEnabled", "true");
        builder.UseSetting("Email:Mode", "Smtp");
        builder.UseSetting("Email:From", "no-reply@boarding-house.test");
        builder.UseSetting("Email:Smtp:Host", "smtp.test");
        builder.UseSetting("EmailVerification:LinkUrl", "https://app.test/verify-email");
        builder.UseSetting("PasswordReset:LinkUrl", PasswordResetLinkUrl);
        builder.UseSetting("App:PortalBaseUrl", PortalBaseUrl);
        // Most tests register and log in at once; EmailVerificationApiFactory turns it on
        builder.UseSetting("Auth:RequireEmailVerification", "false");
        // Every test request comes from the same unknown address; RateLimitingIntegrationTests sets low limits
        builder.UseSetting("RateLimiting:RequestsPerUser", "100000");
        builder.UseSetting("RateLimiting:AnonymousRequestsPerIp", "100000");
        builder.UseSetting("RateLimiting:AuthRequestsPerIp", "100000");
        builder.UseSetting("RateLimiting:OnlinePaymentRequestsPerUser", "100000");

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IStorageProvider>();
            services.AddSingleton<IStorageProvider>(Storage);

            services.RemoveAll<IPasswordHasher>();
            services.AddSingleton<IPasswordHasher>(new BcryptPasswordHasher(workFactor: 4));

            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(Email);

            services.RemoveAll<IBackgroundJobQueue>();
            services.AddSingleton<IBackgroundJobQueue>(BackgroundJobs);

            services.RemoveAll<IMeterReadingRecognizer>();
            services.AddSingleton<IMeterReadingRecognizer>(MeterReadings);

            // Configures the named client only: AddHttpClient<IPaymentGateway, MoMoGateway> again would register a
            // second MoMo adapter
            services.AddHttpClient(MoMoGateway.HttpClientName).ConfigurePrimaryHttpMessageHandler(MoMo.CreateHandler);
        });

        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = _database!.ConnectionString,
                ["ConnectionStrings:Redis"] = _redis!.ConnectionString,
                ["Serilog:MinimumLevel:Default"] = "Warning",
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
        var database = SharedTestInfrastructure.CreateDatabaseAsync();
        var redis = SharedTestInfrastructure.RentRedisDatabaseAsync();
        try
        {
            await Task.WhenAll(database, redis);
        }
        catch
        {
            _database = database.IsCompletedSuccessfully ? database.Result : null;
            _redis = redis.IsCompletedSuccessfully ? redis.Result : null;
            await ReleaseSharedResourcesAsync(suppressErrors: true);
            throw;
        }

        _database = database.Result;
        _redis = redis.Result;

        await BuildHostAsync(this);
    }

    // WithWebHostBuilder builds its host lazily, outside HostBuildLock: use this instead.
    public async Task<WebApplicationFactory<Program>> WithWebHostBuilderAsync(Action<IWebHostBuilder> configuration)
    {
        var derived = WithWebHostBuilder(configuration);
        await BuildHostAsync(derived);
        return derived;
    }

    // A host listening on a free local port, for what TestServer does not reproduce
    public async Task<WebApplicationFactory<Program>> StartOnKestrelAsync(Action<IWebHostBuilder>? configuration = null)
    {
        var derived = WithWebHostBuilder(configuration ?? (_ => { }));
        // UseKestrel(0) falls back to port 5000, which another host or macOS may hold
        derived.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        await HostBuildLock.WaitAsync();
        try
        {
            derived.StartServer();
        }
        finally
        {
            HostBuildLock.Release();
        }

        return derived;
    }

    private static async Task BuildHostAsync(WebApplicationFactory<Program> factory)
    {
        await HostBuildLock.WaitAsync();
        try
        {
            _ = factory.Services;
        }
        finally
        {
            HostBuildLock.Release();
        }
    }

    public async Task ResetAsync()
    {
        using var scope = Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await context.Database.ExecuteSqlRawAsync(SharedTestInfrastructure.TruncateAllTablesSql);

        Storage.Files.Clear();
        Storage.FailOnDelete = false;
        MoMo.Reset();
        Email.Reset();
        BackgroundJobs.Reset();
        MeterReadings.Reset();

        await _redis!.FlushAsync();
    }

    public Task RunBackgroundJobsAsync() => BackgroundJobs.RunPendingAsync(Services);

    public async Task GrantPlatformAdminRoleAsync(Guid userId)
    {
        using var scope = Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        await RbacSeeder.SeedAsync(context);

        var role = await context.Roles.SingleAsync(r => r.Slug == "platform_admin");

        context.UserRoles.Add(UserRole.Create(userId, role, SentinelActors.System));

        await context.SaveChangesAsync();
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        var hostStopped = false;
        try
        {
            await base.DisposeAsync();
            hostStopped = true;
        }
        finally
        {
            await ReleaseSharedResourcesAsync(suppressErrors: !hostStopped);
        }
    }

    // suppressErrors while another exception is in flight: that one says what went wrong, a failed cleanup does not.
    private async Task ReleaseSharedResourcesAsync(bool suppressErrors)
    {
        var database = _database;
        var redis = _redis;
        _database = null;
        _redis = null;

        var release = Task.WhenAll(
            database is null ? Task.CompletedTask : SharedTestInfrastructure.DropDatabaseAsync(database),
            redis is null ? Task.CompletedTask : SharedTestInfrastructure.ReturnRedisDatabaseAsync(redis));
        try
        {
            await release;
        }
        catch when (suppressErrors)
        {
        }
    }
}
