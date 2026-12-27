using System.Reflection;
using BoardingHouse.Application.Events;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.UnitTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace BoardingHouse.UnitTests.Persistence;

public class UnitOfWorkDomainEventTests
{
    private sealed record Happened(Guid UserId) : IDomainEvent;

    private sealed record FollowUp(Guid UserId) : IDomainEvent;

    private sealed class DelegateHandler<TEvent>(Func<TEvent, Task> handle) : IDomainEventHandler<TEvent>
        where TEvent : IDomainEvent
    {
        public Task HandleAsync(TEvent domainEvent, CancellationToken cancellationToken) => handle(domainEvent);
    }

    private static AppDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static UnitOfWork CreateUnitOfWork(AppDbContext context, Action<IServiceCollection> handlers)
    {
        var services = new ServiceCollection();
        handlers(services);
        return new UnitOfWork(
            context, new DomainEventDispatcher(services.BuildServiceProvider()), NullLogger<UnitOfWork>.Instance);
    }

    private static void On<TEvent>(IServiceCollection services, Func<TEvent, Task> handle) where TEvent : IDomainEvent =>
        services.AddScoped<IDomainEventHandler<TEvent>>(_ => new DelegateHandler<TEvent>(handle));

    private static void On<TEvent>(IServiceCollection services, Action<TEvent> handle) where TEvent : IDomainEvent =>
        On<TEvent>(services, e =>
        {
            handle(e);
            return Task.CompletedTask;
        });

    // Raise is protected so only the entity raises its own events; these tests need any tracked entity to raise one
    private static void Raise(Entity entity, IDomainEvent domainEvent) =>
        typeof(Entity).GetMethod("Raise", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(entity, [domainEvent]);

    private static User NewUser(string fullName) =>
        TestEntities.New<User>(new { Email = $"{Guid.NewGuid()}@test.com", PasswordHash = "hashed-password", FullName = fullName, CreatedBy = SentinelActors.System });

    [Fact]
    public async Task SaveChangesAsync_HandlerChange_IsSavedWithTheChangeThatRaisedTheEvent()
    {
        using var context = CreateContext();
        var unitOfWork = CreateUnitOfWork(context, services =>
            On<Happened>(services, e => context.Users.Local.Single(u => u.Id == e.UserId).Rename("Renamed by handler")));
        var user = NewUser("Original");
        context.Users.Add(user);
        Raise(user, new Happened(user.Id));

        await unitOfWork.SaveChangesAsync();

        var saved = await context.Users.AsNoTracking().SingleAsync(u => u.Id == user.Id);
        Assert.Equal("Renamed by handler", saved.FullName);
    }

    [Fact]
    public async Task SaveChangesAsync_EventRaisedByHandler_IsDispatchedInTheSameSave()
    {
        var log = new List<string>();
        using var context = CreateContext();
        var unitOfWork = CreateUnitOfWork(context, services =>
        {
            On<Happened>(services, e =>
            {
                log.Add("happened");
                Raise(context.Users.Local.Single(u => u.Id == e.UserId), new FollowUp(e.UserId));
            });
            On<FollowUp>(services, _ => log.Add("follow-up"));
        });
        var user = NewUser("User");
        context.Users.Add(user);
        Raise(user, new Happened(user.Id));

        await unitOfWork.SaveChangesAsync();

        Assert.Equal(["happened", "follow-up"], log);
    }

    [Fact]
    public async Task SaveChangesAsync_DispatchedEvent_IsNotDispatchedAgainOnTheNextSave()
    {
        var count = 0;
        using var context = CreateContext();
        var unitOfWork = CreateUnitOfWork(context, services => On<Happened>(services, _ => count++));
        var user = NewUser("User");
        context.Users.Add(user);
        Raise(user, new Happened(user.Id));

        await unitOfWork.SaveChangesAsync();
        user.Rename("Changed");
        await unitOfWork.SaveChangesAsync();

        Assert.Equal(1, count);
    }

    [Fact]
    public async Task SaveChangesAsync_HandlerThrows_SavesNothing()
    {
        using var context = CreateContext();
        var unitOfWork = CreateUnitOfWork(context, services =>
            On<Happened>(services, _ => throw new DomainException("boom")));
        var user = NewUser("User");
        context.Users.Add(user);
        Raise(user, new Happened(user.Id));

        await Assert.ThrowsAsync<DomainException>(() => unitOfWork.SaveChangesAsync());

        Assert.False(await context.Users.AsNoTracking().AnyAsync());
    }

    [Fact]
    public async Task AfterCommit_RegisteredByAHandler_RunsOnceAfterTheSave()
    {
        var runs = new List<bool>();
        using var context = CreateContext();
        UnitOfWork unitOfWork = null!;
        var user = NewUser("User");
        unitOfWork = CreateUnitOfWork(context, services => On<Happened>(services, _ =>
            unitOfWork.AfterCommit(async () => runs.Add(await context.Users.AsNoTracking().AnyAsync(u => u.Id == user.Id)))));
        context.Users.Add(user);
        Raise(user, new Happened(user.Id));

        await unitOfWork.SaveChangesAsync();
        await unitOfWork.SaveChangesAsync();

        Assert.Equal([true], runs);
    }

    [Fact]
    public async Task AfterCommit_ActionFails_TheSaveSucceedsAndTheOthersRun()
    {
        var ran = false;
        using var context = CreateContext();
        var unitOfWork = CreateUnitOfWork(context, _ => { });
        context.Users.Add(NewUser("User"));
        unitOfWork.AfterCommit(() => throw new InvalidOperationException("boom"));
        unitOfWork.AfterCommit(() => Task.FromResult(ran = true));

        await unitOfWork.SaveChangesAsync();

        Assert.True(ran);
        Assert.True(await context.Users.AsNoTracking().AnyAsync());
    }

    [Fact]
    public async Task DiscardChanges_DropsTheWaitingActions()
    {
        var ran = false;
        using var context = CreateContext();
        var unitOfWork = CreateUnitOfWork(context, _ => { });
        unitOfWork.AfterCommit(() => Task.FromResult(ran = true));

        unitOfWork.DiscardChanges();
        await unitOfWork.SaveChangesAsync();

        Assert.False(ran);
    }
}
