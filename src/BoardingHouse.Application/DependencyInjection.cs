using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using BoardingHouse.Application.Events;
using BoardingHouse.Application.Jobs;
using BoardingHouse.Application.Services;
using BoardingHouse.Application.Services.Authentication;
using BoardingHouse.Application.Services.Email;
using BoardingHouse.Application.Services.Messaging;
using BoardingHouse.Application.Services.Notifications;
using BoardingHouse.Application.Services.Storage;
using BoardingHouse.Application.Services.Tasks;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Domain.Payments;
using BoardingHouse.Domain.Tasks;

namespace BoardingHouse.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IUserService, UserService>();
        services.AddScoped<IRoleService, RoleService>();
        services.AddScoped<IOrganizationService, OrganizationService>();
        services.AddScoped<IOrganizationSettingsService, OrganizationSettingsService>();
        services.AddScoped<IOrganizationPaymentGatewayService, OrganizationPaymentGatewayService>();
        services.AddScoped<IOrganizationMemberService, OrganizationMemberService>();
        services.AddScoped<IPropertyService, PropertyService>();
        services.AddScoped<IRoomService, RoomService>();
        services.AddScoped<IRoomAssetService, RoomAssetService>();
        services.AddScoped<IRoomAssetConditionHistoryService, RoomAssetConditionHistoryService>();
        services.AddScoped<IUtilityServiceService, UtilityServiceService>();
        services.AddScoped<ILeaseService, LeaseService>();
        services.AddScoped<ILeaseUtilityServiceService, LeaseUtilityServiceService>();
        services.AddScoped<IUtilityReadingService, UtilityReadingService>();
        services.AddScoped<IMeterReadingRecognitionService, MeterReadingRecognitionService>();
        services.AddScoped<ITenantProfileService, TenantProfileService>();
        services.AddScoped<ITenantService, TenantService>();
        services.AddScoped<IInvoiceService, InvoiceService>();
        services.AddScoped<IPermissionService, PermissionService>();
        services.AddScoped<IPaymentService, PaymentService>();
        services.AddScoped<IOnlinePaymentService, OnlinePaymentService>();
        services.AddScoped<ITaskService, TaskService>();
        services.AddScoped<IDepositReturnService, DepositReturnService>();

        services.AddScoped<IOrganizationScopeAccessor, OrganizationScopeAccessor>();
        services.AddScoped<IMediaAttachmentService, MediaAttachmentService>();
        services.AddScoped<IMediaCollectionService, MediaCollectionService>();
        services.AddScoped<IMediaUploader, MediaUploader>();
        services.AddScoped<InvoiceBillingInputLoader>();
        services.AddScoped<InvoiceLateFeeResolver>();
        services.AddScoped<IInvoiceGenerator, InvoiceGenerator>();
        services.AddScoped<IInvoiceGenerationService, InvoiceGenerationService>();
        services.AddScoped<InvoiceSender>();
        services.AddScoped<IInvoiceSendingService, InvoiceSendingService>();

        services.AddScoped<IDomainEventDispatcher, DomainEventDispatcher>();
        services.AddScoped<IDomainEventHandler<PaymentConfirmed>, InvoicePaymentHandler>();
        services.AddScoped<IDomainEventHandler<PaymentVoided>, InvoicePaymentHandler>();
        services.AddScoped<IDomainEventHandler<LeaseActivated>, RoomOccupancyHandler>();
        services.AddScoped<IDomainEventHandler<LeaseEnded>, RoomOccupancyHandler>();
        services.AddScoped<IDomainEventHandler<PasswordChanged>, SessionRevocationHandler>();
        services.AddScoped<IDomainEventHandler<UserDeactivated>, SessionRevocationHandler>();
        services.AddScoped<IDomainEventHandler<InvoiceSent>, InvoiceNotificationHandler>();
        services.AddScoped<IDomainEventHandler<InvoiceBecameOverdue>, InvoiceNotificationHandler>();
        services.AddScoped<IDomainEventHandler<InvoicePaymentApplied>, InvoiceNotificationHandler>();
        services.AddScoped<IDomainEventHandler<TaskAssigned>, TaskNotificationHandler>();

        services.AddScoped<IVietQrService, VietQrService>();
        services.AddScoped<ITenantPortalService, TenantPortalService>();
        services.AddScoped<IDashboardService, DashboardService>();
        services.AddScoped<ITaskSynchronizer, TaskSynchronizer>();
        services.AddScoped<IMessageDispatcher, MessageDispatcher>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<INotificationPublisher, NotificationPublisher>();
        services.AddScoped<INotificationChannelSender, EmailNotificationSender>();
        services.AddScoped<IEmailVerificationService, EmailVerificationService>();
        services.AddScoped<IPasswordResetService, PasswordResetService>();
        services.AddScoped<EmailLinkThrottle>();
        services.AddScoped<LoginThrottle>();

        services.AddScoped<ExpireLeasesJob>();
        services.AddScoped<MarkOverdueInvoicesJob>();
        services.AddScoped<GenerateDueInvoicesJob>();
        services.AddScoped<VoidExpiredOnlinePaymentsJob>();
        services.AddScoped<SyncTasksJob>();
        services.AddScoped<SendVerificationEmailJob>();
        services.AddScoped<SendPasswordResetEmailJob>();
        services.AddScoped<ReleaseUnverifiedAccountsJob>();
        services.AddScoped<DispatchPendingNotificationsJob>();
        services.AddScoped<PurgeOldNotificationsJob>();
        services.AddScoped<RemindUpcomingInvoicesJob>();
        services.AddScoped<NotifyExpiringLeasesJob>();
        services.AddScoped<NotifyDueTasksJob>();

        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly);

        // Stop at the first failed rule within a property so each field surfaces a single error.
        ValidatorOptions.Global.DefaultRuleLevelCascadeMode = CascadeMode.Stop;

        return services;
    }
}
