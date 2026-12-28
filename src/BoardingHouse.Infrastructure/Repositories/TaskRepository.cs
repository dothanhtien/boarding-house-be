using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Tasks;
using BoardingHouse.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BoardingHouse.Infrastructure.Repositories;

public class TaskRepository(AppDbContext context) : Repository<TaskItem>(context), ITaskRepository
{
    public Task<TaskItem?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken = default) =>
        Context.Tasks
            .FromSql($"SELECT * FROM tasks WHERE id = {id} FOR UPDATE")
            .FirstOrDefaultAsync(cancellationToken);

    // ORDER BY id: two syncs of the same kind (job + a room sync) lock the rows in the same order, so they wait for
    // each other instead of deadlocking. Two statements, not "{roomId}::uuid IS NULL OR ...", so the planner always
    // filters on room_id when there is a room
    public Task<List<TaskItem>> ListOpenSystemForUpdateAsync(
        Guid organizationId, string kind, Guid? roomId = null, CancellationToken cancellationToken = default) =>
        (roomId is { } id
            ? Context.Tasks.FromSql($"""
                SELECT * FROM tasks
                WHERE organization_id = {organizationId} AND kind = {kind} AND source = 'SYSTEM'
                    AND status IN ('OPEN', 'IN_PROGRESS') AND room_id = {id}
                ORDER BY id
                FOR UPDATE
                """)
            : Context.Tasks.FromSql($"""
                SELECT * FROM tasks
                WHERE organization_id = {organizationId} AND kind = {kind} AND source = 'SYSTEM'
                    AND status IN ('OPEN', 'IN_PROGRESS')
                ORDER BY id
                FOR UPDATE
                """))
        .ToListAsync(cancellationToken);
}
