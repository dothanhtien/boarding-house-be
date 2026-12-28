using Serilog.Events;

namespace BoardingHouse.Api.Common.Logging;

public static class RequestLogLevel
{
    public static LogEventLevel For(HttpContext httpContext, double elapsedMilliseconds, Exception? exception) =>
        exception is not null || httpContext.Response.StatusCode >= 500 ? LogEventLevel.Error
        : httpContext.Request.Path.StartsWithSegments("/health") ? LogEventLevel.Verbose
        // A WebSocket's duration is how long it stayed open, not a response time
        : httpContext.Response.StatusCode == StatusCodes.Status101SwitchingProtocols ? LogEventLevel.Verbose
        : LogEventLevel.Information;
}
