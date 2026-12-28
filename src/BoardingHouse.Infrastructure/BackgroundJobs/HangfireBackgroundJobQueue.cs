using System.Linq.Expressions;
using Hangfire;
using BoardingHouse.Application.Services.BackgroundJobs;

namespace BoardingHouse.Infrastructure.BackgroundJobs;

public sealed class HangfireBackgroundJobQueue(IBackgroundJobClient client) : IBackgroundJobQueue
{
    public void Enqueue<TJob>(Expression<Func<TJob, Task>> job) where TJob : notnull => client.Enqueue(job);
}
