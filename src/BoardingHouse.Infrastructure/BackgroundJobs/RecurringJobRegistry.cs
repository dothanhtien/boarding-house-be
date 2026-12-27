using BoardingHouse.Application.Jobs;
using Hangfire;
using Microsoft.Extensions.Hosting;

namespace BoardingHouse.Infrastructure.BackgroundJobs;

public class RecurringJobRegistry(IRecurringJobManager recurringJobManager) : IHostedService
{
    public const string ExpireLeases = "expire-leases";
    public const string MarkOverdueInvoices = "mark-overdue-invoices";
    public const string GenerateDueInvoices = "generate-due-invoices";
    public const string VoidExpiredOnlinePayments = "void-expired-online-payments";
    public const string SyncTasks = "sync-tasks";
    public const string ReleaseUnverifiedAccounts = "release-unverified-accounts";
    public const string DispatchNotifications = "dispatch-notifications";
    public const string PurgeNotifications = "purge-notifications";
    public const string RemindUpcomingInvoices = "remind-upcoming-invoices";
    public const string NotifyExpiringLeases = "notify-expiring-leases";
    public const string NotifyDueTasks = "notify-due-tasks";

    private static readonly RecurringJobOptions UtcOptions = new() { TimeZone = TimeZoneInfo.Utc };

    public Task StartAsync(CancellationToken cancellationToken)
    {
        recurringJobManager.AddOrUpdate<ExpireLeasesJob>(
            ExpireLeases,
            job => job.RunAsync(CancellationToken.None),
            "5 0 * * *",
            UtcOptions);

        recurringJobManager.AddOrUpdate<MarkOverdueInvoicesJob>(
            MarkOverdueInvoices,
            job => job.RunAsync(CancellationToken.None),
            "15 0 * * *",
            UtcOptions);

        recurringJobManager.AddOrUpdate<GenerateDueInvoicesJob>(
            GenerateDueInvoices,
            job => job.RunAsync(CancellationToken.None),
            "30 0 * * *",
            UtcOptions);

        recurringJobManager.AddOrUpdate<VoidExpiredOnlinePaymentsJob>(
            VoidExpiredOnlinePayments,
            job => job.RunAsync(CancellationToken.None),
            "*/10 * * * *",
            UtcOptions);

        recurringJobManager.AddOrUpdate<SyncTasksJob>(
            SyncTasks,
            job => job.RunAsync(CancellationToken.None),
            "*/15 * * * *",
            UtcOptions);

        recurringJobManager.AddOrUpdate<ReleaseUnverifiedAccountsJob>(
            ReleaseUnverifiedAccounts,
            job => job.RunAsync(CancellationToken.None),
            // 01:00 in Vietnam, when nobody is likely to be opening a verification link
            "0 18 * * *",
            UtcOptions);

        recurringJobManager.AddOrUpdate<DispatchPendingNotificationsJob>(
            DispatchNotifications,
            job => job.RunAsync(CancellationToken.None),
            "* * * * *",
            UtcOptions);

        recurringJobManager.AddOrUpdate<PurgeOldNotificationsJob>(
            PurgeNotifications,
            job => job.RunAsync(CancellationToken.None),
            "30 18 * * *",
            UtcOptions);

        recurringJobManager.AddOrUpdate<RemindUpcomingInvoicesJob>(
            RemindUpcomingInvoices,
            job => job.RunAsync(CancellationToken.None),
            "45 0 * * *",
            UtcOptions);

        recurringJobManager.AddOrUpdate<NotifyExpiringLeasesJob>(
            NotifyExpiringLeases,
            job => job.RunAsync(CancellationToken.None),
            "50 0 * * *",
            UtcOptions);

        recurringJobManager.AddOrUpdate<NotifyDueTasksJob>(
            NotifyDueTasks,
            job => job.RunAsync(CancellationToken.None),
            "55 0 * * *",
            UtcOptions);

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
