using System.Linq.Expressions;

namespace BoardingHouse.Application.Services.BackgroundJobs;

/// <summary>
/// Runs a job once, soon, on a background worker (Hangfire). The call is serialized: pass only values (ids,
/// strings), never entities, and <c>CancellationToken.None</c> for the token.
/// </summary>
public interface IBackgroundJobQueue
{
    void Enqueue<TJob>(Expression<Func<TJob, Task>> job) where TJob : notnull;
}
