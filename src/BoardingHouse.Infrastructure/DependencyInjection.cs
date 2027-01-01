using Hangfire;
using Hangfire.PostgreSql;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services;
using BoardingHouse.Application.Services.BackgroundJobs;
using BoardingHouse.Application.Services.Caching;
using BoardingHouse.Application.Services.Email;
using BoardingHouse.Application.Services.EmailVerification;
using BoardingHouse.Application.Services.MeterReadings;
using BoardingHouse.Application.Services.Messaging;
using BoardingHouse.Application.Services.PasswordReset;
using BoardingHouse.Application.Services.PaymentGateways;
using BoardingHouse.Application.Services.Security;
using BoardingHouse.Application.Services.Storage;
using BoardingHouse.Application.Services.Tasks;
using BoardingHouse.Application.Services.Throttling;
using BoardingHouse.Infrastructure.BackgroundJobs;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Infrastructure.Persistence.Interceptors;
using BoardingHouse.Infrastructure.Queries;
using BoardingHouse.Infrastructure.Queries.Tasks;
using BoardingHouse.Infrastructure.Repositories;
using BoardingHouse.Infrastructure.Services;
using BoardingHouse.Infrastructure.Services.Caching;
using BoardingHouse.Infrastructure.Services.Email;
using BoardingHouse.Infrastructure.Services.MeterReadings;
using BoardingHouse.Infrastructure.Services.PaymentGateways.MoMo;
using BoardingHouse.Infrastructure.Services.PaymentGateways.VnPay;
using BoardingHouse.Infrastructure.Services.Security;
using BoardingHouse.Infrastructure.Services.Storage;
using BoardingHouse.Infrastructure.Services.Throttling;

namespace BoardingHouse.Infrastructure;

public static class DependencyInjection
{
    public const string DataProtectionApplicationName = "BoardingHouse";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration) =>
        services
            .AddPersistence(configuration)
            .AddRepositories()
            .AddCaching(configuration)
            .AddMediaStorage(configuration)
            .AddMeterReadings()
            .AddPaymentGateways(configuration)
            .AddSecurity()
            .AddMessaging(configuration)
            .AddBackgroundJobs(configuration);

    private static IServiceCollection AddPersistence(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<AppDbContext>((sp, options) =>
            options.UseNpgsql(configuration.GetConnectionString("DefaultConnection"))
                .AddInterceptors(new AuditableEntitySaveChangesInterceptor(
                    sp.GetRequiredService<ICurrentUserAccessor>(),
                    sp.GetRequiredService<ILogger<AuditableEntitySaveChangesInterceptor>>()))
                .UseSnakeCaseNamingConvention());

        services.AddScoped<IUnitOfWork, UnitOfWork>();

        return services;
    }

    private static IServiceCollection AddRepositories(this IServiceCollection services)
    {
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IRefreshTokenRepository, RefreshTokenRepository>();
        services.AddScoped<IRoleRepository, RoleRepository>();
        services.AddScoped<IOrganizationRepository, OrganizationRepository>();
        services.AddScoped<IOrganizationSettingsRepository, OrganizationSettingsRepository>();
        services.AddScoped<IPropertyRepository, PropertyRepository>();
        services.AddScoped<IRoomRepository, RoomRepository>();
        services.AddScoped<IUtilityServiceRepository, UtilityServiceRepository>();
        services.AddScoped<IMediaAssetRepository, MediaAssetRepository>();
        services.AddScoped<IRoomAssetRepository, RoomAssetRepository>();
        services.AddScoped<ILeaseRepository, LeaseRepository>();
        services.AddScoped<IUtilityReadingRepository, UtilityReadingRepository>();
        services.AddScoped<ITenantProfileRepository, TenantProfileRepository>();
        services.AddScoped<IInvoiceRepository, InvoiceRepository>();
        services.AddScoped<ILeaseExpiryNoticeRepository, LeaseExpiryNoticeRepository>();
        services.AddScoped<ITaskNoticeRepository, TaskNoticeRepository>();
        services.AddScoped<IInvoiceGenerationRunRepository, InvoiceGenerationRunRepository>();
        services.AddScoped<IPaymentRepository, PaymentRepository>();
        services.AddScoped<IOrganizationPaymentGatewayRepository, OrganizationPaymentGatewayRepository>();
        services.AddScoped<IPaymentTransactionRepository, PaymentTransactionRepository>();
        services.AddScoped<ITaskRepository, TaskRepository>();
        services.AddScoped<IDepositReturnRepository, DepositReturnRepository>();
        services.AddScoped<IMessageDeliveryRepository, MessageDeliveryRepository>();
        services.AddScoped<INotificationRepository, NotificationRepository>();
        services.AddScoped<IEmailVerificationTokenRepository, EmailVerificationTokenRepository>();
        services.AddScoped<IPasswordResetTokenRepository, PasswordResetTokenRepository>();

        services.AddScoped<ITenantPortalQueries, TenantPortalQueries>();
        services.AddScoped<IDashboardQueries, DashboardQueries>();
        services.AddScoped<IUserQueries, UserQueries>();
        services.AddScoped<ILeaseQueries, LeaseQueries>();
        services.AddScoped<IInvoiceQueries, InvoiceQueries>();
        services.AddScoped<IPaymentQueries, PaymentQueries>();
        services.AddScoped<IPropertyQueries, PropertyQueries>();
        services.AddScoped<IRoomQueries, RoomQueries>();
        services.AddScoped<IUtilityQueries, UtilityQueries>();
        services.AddScoped<ITenantQueries, TenantQueries>();
        services.AddScoped<IOrganizationQueries, OrganizationQueries>();
        services.AddScoped<IRoleQueries, RoleQueries>();
        services.AddScoped<ITaskQueries, TaskQueries>();
        services.AddScoped<IDepositReturnQueries, DepositReturnQueries>();
        services.AddScoped<INotificationQueries, NotificationQueries>();
        services.AddScoped<INotificationRecipientQueries, NotificationRecipientQueries>();

        services.AddScoped<ITaskProvider, MissingUtilityReadingTaskProvider>();
        services.AddScoped<ITaskProvider, OverdueInvoiceTaskProvider>();
        services.AddScoped<ITaskProvider, ExpiringLeaseTaskProvider>();
        services.AddScoped<ITaskProvider, UnactivatedLeaseTaskProvider>();

        return services;
    }

    private static IServiceCollection AddCaching(this IServiceCollection services, IConfiguration configuration)
    {
        // Not aborting on a failed connect: with Redis down at startup the app still starts, and fails open
        services.AddSingleton<IConnectionMultiplexer>(_ =>
        {
            var options = ConfigurationOptions.Parse(configuration.GetConnectionString("Redis")!);
            options.AbortOnConnectFail = false;
            return ConnectionMultiplexer.Connect(options);
        });

        services.AddStackExchangeRedisCache(options => options.InstanceName = "BoardingHouse");
        services.AddOptions<RedisCacheOptions>()
            .Configure<IConnectionMultiplexer>((options, redis) =>
                options.ConnectionMultiplexerFactory = () => Task.FromResult(redis));

        services.AddScoped<IUserCache, UserCache>();
        services.AddScoped<IRolePermissionCache, RolePermissionCache>();
        services.AddScoped<IOrganizationMembershipCache, OrganizationMembershipCache>();
        services.AddScoped<IAttemptLimiter, RedisAttemptLimiter>();

        return services;
    }

    private static IServiceCollection AddMediaStorage(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<CloudinaryOptions>()
            .Bind(configuration.GetSection(CloudinaryOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<IStorageProvider, CloudinaryStorageProvider>();

        return services;
    }

    private static IServiceCollection AddMeterReadings(this IServiceCollection services)
    {
        services.AddSingleton<IMeterReadingRecognizer, OnnxMeterReadingRecognizer>();

        return services;
    }

    private static IServiceCollection AddPaymentGateways(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<VnPayOptions>()
            .Bind(configuration.GetSection(VnPayOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<MoMoOptions>()
            .Bind(configuration.GetSection(MoMoOptions.SectionName))
            .ValidateDataAnnotations()
            .Validate(o => o.HasHttpsBaseUrl, MoMoOptions.BaseUrlMustBeHttpsMessage)
            .Validate(o => o.HasKnownRequestType, MoMoOptions.UnknownRequestTypeMessage)
            .ValidateOnStart();

        services.AddSingleton<IPaymentGateway, VnPayGateway>();
        services.AddHttpClient<IPaymentGateway, MoMoGateway>(
            MoMoGateway.HttpClientName, client => client.Timeout = MoMoGateway.RequestTimeout);

        return services;
    }

    private static IServiceCollection AddSecurity(this IServiceCollection services)
    {
        services.AddSingleton<ITokenService, TokenService>();
        services.AddSingleton<IPasswordHasher>(new BcryptPasswordHasher());

        services.AddDataProtection()
            .SetApplicationName(DataProtectionApplicationName)
            .PersistKeysToDbContext<AppDbContext>();
        services.AddSingleton<ISecretProtector, DataProtectionSecretProtector>();

        return services;
    }

    private static IServiceCollection AddMessaging(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<EmailOptions>()
            .Bind(configuration.GetSection(EmailOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<EmailOptions>, EmailOptionsValidator>();

        services.AddOptions<SmtpOptions>()
            .Bind(configuration.GetSection(SmtpOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<SmtpOptions>, SmtpOptionsValidator>();

        services.AddSingleton<IEmailSender, SmtpEmailSender>();
        services.AddHostedService<EmailConfigurationCheck>();

        services.AddOptions<AppOptions>()
            .Bind(configuration.GetSection(AppOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<AppOptions>, AppOptionsValidator>();

        services.AddOptions<AuthOptions>()
            .Bind(configuration.GetSection(AuthOptions.SectionName))
            .Validate(
                o => o.LoginLimits is { FailuresPerIdentifier: > 0, FailuresPerIp: > 0 } && o.LoginLimits.Window > TimeSpan.Zero,
                "Auth:LoginLimits must be positive")
            .ValidateOnStart();

        services.AddOptions<EmailVerificationOptions>()
            .Bind(configuration.GetSection(EmailVerificationOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<EmailVerificationOptions>, EmailVerificationOptionsValidator>();
        services.AddOptions<PasswordResetOptions>()
            .Bind(configuration.GetSection(PasswordResetOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<PasswordResetOptions>, PasswordResetOptionsValidator>();

        return services;
    }

    private static IServiceCollection AddBackgroundJobs(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<BackgroundJobsOptions>()
            .Bind(configuration.GetSection(BackgroundJobsOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddHangfire(config => config
            .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
            .UseSimpleAssemblyNameTypeSerializer()
            .UseRecommendedSerializerSettings()
            // No automatic retry: recurring jobs catch up on their next run
            .UseFilter(new AutomaticRetryAttribute { Attempts = 0 })
            .UsePostgreSqlStorage(
                options => options.UseNpgsqlConnection(configuration.GetConnectionString("DefaultConnection")),
                new PostgreSqlStorageOptions
                {
                    SchemaName = BackgroundJobsOptions.SchemaName,
                    // Default 15 s: a verification mail sent from a job would wait that long
                    QueuePollInterval = BackgroundJobsOptions.QueuePollInterval
                }));

        services.AddSingleton<IBackgroundJobQueue, HangfireBackgroundJobQueue>();

        var options = configuration.GetSection(BackgroundJobsOptions.SectionName).Get<BackgroundJobsOptions>()
            ?? new BackgroundJobsOptions();

        if (options.Enabled)
        {
            services.AddHangfireServer(server => server.WorkerCount = options.WorkerCount);
            services.AddHostedService<RecurringJobRegistry>();
        }

        return services;
    }
}
