using BoardingHouse.Api.Realtime;
using BoardingHouse.Application.Services.Notifications;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using WebSocketOptions = Microsoft.AspNetCore.Builder.WebSocketOptions;

namespace BoardingHouse.Api.Extensions;

public static class RealtimeExtensions
{
    // Clients only send the handshake and pings
    private const long MaxReceiveMessageBytes = 1024;

    // A reserved name no site can have
    private const string UnreachableOrigin = "https://no-origin-configured.invalid";

    public static IServiceCollection AddRealtime(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSignalR(options => options.MaximumReceiveMessageSize = MaxReceiveMessageBytes);
        services.AddSingleton<IUserIdProvider, SubjectUserIdProvider>();
        services.AddSingleton<INotificationSignal, SignalRNotificationSignal>();

        // CORS does not cover WebSockets: without this, another site could open one with the user's cookie
        services.Configure<WebSocketOptions>(options =>
        {
            foreach (var origin in configuration.GetFrontendOrigins())
            {
                options.AllowedOrigins.Add(origin);
            }

            // An empty list would allow every origin, unlike CORS
            if (options.AllowedOrigins.Count == 0)
            {
                options.AllowedOrigins.Add(UnreachableOrigin);
            }
        });

        return services;
    }

    public static void MapRealtimeHubs(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapHub<NotificationHub>(NotificationHub.Path, options =>
        {
            // The other transports need sticky sessions once the API runs on several instances
            options.Transports = HttpTransportType.WebSockets;
            options.CloseOnAuthenticationExpiration = true;
        });
    }
}
