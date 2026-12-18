using System.Collections.Concurrent;
using System.Linq.Expressions;
using Microsoft.Extensions.DependencyInjection;
using BoardingHouse.Application.Services.BackgroundJobs;

namespace BoardingHouse.IntegrationTests.Fixtures;

// Keeps enqueued jobs until the test runs them (PostgresApiFactory.RunBackgroundJobsAsync), each in its own scope
// as a Hangfire worker would
public class FakeBackgroundJobQueue : IBackgroundJobQueue
{
    private readonly ConcurrentQueue<Func<IServiceProvider, Task>> _pending = new();

    public int PendingCount => _pending.Count;

    public void Enqueue<TJob>(Expression<Func<TJob, Task>> job) where TJob : notnull
    {
        var run = job.Compile();
        _pending.Enqueue(services => run(services.GetRequiredService<TJob>()));
    }

    public async Task RunPendingAsync(IServiceProvider services)
    {
        while (_pending.TryDequeue(out var job))
        {
            using var scope = services.CreateScope();
            await job(scope.ServiceProvider);
        }
    }

    public void Reset() => _pending.Clear();
}
