using System.Threading.Channels;
using BoardingHouse.Api.Realtime;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;

namespace BoardingHouse.IntegrationTests.Fixtures;

/// <summary>A browser tab listening for changes of the signed-in user's notifications.</summary>
internal sealed class TestHubConnection : IAsyncDisposable
{
    private static readonly TimeSpan SignalTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan SilenceWindow = TimeSpan.FromMilliseconds(300);

    private readonly HubConnection _connection;
    private readonly Channel<bool> _signals = Channel.CreateUnbounded<bool>();
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private TestHubConnection(HubConnection connection)
    {
        _connection = connection;
        _connection.On(nameof(INotificationHubClient.NotificationsChanged), () => _signals.Writer.TryWrite(true));
        _connection.Closed += _ =>
        {
            _closed.TrySetResult();
            return Task.CompletedTask;
        };
    }

    public static async Task<TestHubConnection> OpenAsync(WebApplicationFactory<Program> factory, string? accessToken)
    {
        var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(factory.Server.BaseAddress, NotificationHub.Path), options =>
            {
                options.Transports = HttpTransportType.WebSockets;
                options.SkipNegotiation = true;
                options.WebSocketFactory = async (context, cancellationToken) =>
                {
                    var client = factory.Server.CreateWebSocketClient();
                    // The cookie, like a browser: it cannot set an Authorization header on a WebSocket
                    client.ConfigureRequest = request =>
                    {
                        if (accessToken is not null)
                        {
                            request.Headers.Cookie = $"accessToken={accessToken}";
                        }
                    };
                    return await client.ConnectAsync(context.Uri, cancellationToken);
                };
            })
            .Build();

        var tab = new TestHubConnection(connection);
        await connection.StartAsync();
        return tab;
    }

    // Fails with a timeout when no signal comes
    public async Task WaitForSignalAsync()
    {
        using var timeout = new CancellationTokenSource(SignalTimeout);
        await _signals.Reader.ReadAsync(timeout.Token);
    }

    public async Task<bool> StaysSilentAsync()
    {
        await Task.Delay(SilenceWindow);
        return !_signals.Reader.TryRead(out _);
    }

    public Task WaitUntilClosedAsync() => _closed.Task.WaitAsync(SignalTimeout);

    public ValueTask DisposeAsync() => _connection.DisposeAsync();
}
