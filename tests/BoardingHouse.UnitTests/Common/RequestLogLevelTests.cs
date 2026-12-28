using BoardingHouse.Api.Common.Logging;
using Microsoft.AspNetCore.Http;
using Serilog.Events;

namespace BoardingHouse.UnitTests.Common;

public class RequestLogLevelTests
{
    private static HttpContext Request(string path, int statusCode)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        context.Response.StatusCode = statusCode;
        return context;
    }

    [Theory]
    [InlineData("/health")]
    [InlineData("/health/ready")]
    [InlineData("/HEALTH")]
    public void For_SuccessfulHealthProbe_IsVerbose(string path)
    {
        Assert.Equal(LogEventLevel.Verbose, RequestLogLevel.For(Request(path, 200), 1, null));
    }

    [Fact]
    public void For_ClosedWebSocket_IsVerbose()
    {
        Assert.Equal(LogEventLevel.Verbose, RequestLogLevel.For(Request("/hubs/notifications", 101), 900_000, null));
    }

    [Theory]
    [InlineData("/hubs/notifications", 401)]
    [InlineData("/api/auth/me", 200)]
    [InlineData("/api/auth/me", 401)]
    [InlineData("/api/invoices/1", 404)]
    [InlineData("/healthz", 200)]
    [InlineData("/api/health", 200)]
    public void For_OtherRequest_IsInformation(string path, int statusCode)
    {
        Assert.Equal(LogEventLevel.Information, RequestLogLevel.For(Request(path, statusCode), 1, null));
    }

    [Theory]
    [InlineData("/api/invoices", 500)]
    [InlineData("/health", 503)]
    public void For_ServerError_IsError(string path, int statusCode)
    {
        Assert.Equal(LogEventLevel.Error, RequestLogLevel.For(Request(path, statusCode), 1, null));
    }

    [Theory]
    [InlineData("/api/invoices")]
    [InlineData("/health")]
    public void For_Exception_IsError(string path)
    {
        Assert.Equal(LogEventLevel.Error, RequestLogLevel.For(Request(path, 200), 1, new InvalidOperationException()));
    }
}
