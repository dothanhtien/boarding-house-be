using Serilog.Events;

namespace BoardingHouse.Api.Common.Logging;

public static class RequestLogLevel
{
    public static LogEventLevel For(HttpContext httpContext, double elapsedMilliseconds, Exception? exception) =>
        exception is not null || httpContext.Response.StatusCode >= 500 ? LogEventLevel.Error
        : httpContext.Request.Path.StartsWithSegments("/health") ? LogEventLevel.Verbose
        : LogEventLevel.Information;
}
