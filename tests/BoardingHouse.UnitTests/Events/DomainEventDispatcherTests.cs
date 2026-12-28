using BoardingHouse.Application.Events;
using BoardingHouse.Domain.Common;
using Microsoft.Extensions.DependencyInjection;

namespace BoardingHouse.UnitTests.Events;

public class DomainEventDispatcherTests
{
    private sealed record Happened(string Name) : IDomainEvent;

    private sealed record Ignored : IDomainEvent;

    private sealed class RecordingHandler(List<string> log, string id) : IDomainEventHandler<Happened>
    {
        public Task HandleAsync(Happened domainEvent, CancellationToken cancellationToken)
        {
            log.Add($"{id}:{domainEvent.Name}");
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task DispatchAsync_CallsEveryHandlerOfTheEventInOrder()
    {
        var log = new List<string>();
        var services = new ServiceCollection()
            .AddScoped<IDomainEventHandler<Happened>>(_ => new RecordingHandler(log, "first"))
            .AddScoped<IDomainEventHandler<Happened>>(_ => new RecordingHandler(log, "second"))
            .BuildServiceProvider();

        await new DomainEventDispatcher(services).DispatchAsync([new Happened("a"), new Ignored(), new Happened("b")], CancellationToken.None);

        Assert.Equal(["first:a", "second:a", "first:b", "second:b"], log);
    }

    [Fact]
    public async Task DispatchAsync_HandlerException_IsNotWrapped()
    {
        var services = new ServiceCollection()
            .AddScoped<IDomainEventHandler<Happened>, ThrowingHandler>()
            .BuildServiceProvider();

        var ex = await Assert.ThrowsAsync<DomainException>(
            () => new DomainEventDispatcher(services).DispatchAsync([new Happened("a")], CancellationToken.None));

        Assert.Equal("boom", ex.Message);
    }

    private sealed class ThrowingHandler : IDomainEventHandler<Happened>
    {
        public Task HandleAsync(Happened domainEvent, CancellationToken cancellationToken) => throw new DomainException("boom");
    }
}
