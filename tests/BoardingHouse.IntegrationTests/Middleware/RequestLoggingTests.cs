using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Serilog;
using Serilog.AspNetCore;
using Serilog.Core;
using Serilog.Events;
using Serilog.Extensions.Hosting;
using BoardingHouse.Application.Common.CurrentOrganization;
using BoardingHouse.Application.DTOs.Auth;
using BoardingHouse.IntegrationTests.Fixtures;

namespace BoardingHouse.IntegrationTests.Middleware;

public class RequestLoggingTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>
{
    [Fact]
    public async Task HandledException_IsLoggedWithTheStatusTheClientGets()
    {
        var (response, log) = await LoginAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal((LogEventLevel.Information, "401"), (log.Level, log.Properties["StatusCode"].ToString()));
        Assert.Equal("\"request-log-test\"", log.Properties["CorrelationId"].ToString());
    }

    [Fact]
    public async Task UnhandledException_IsLoggedAsAnError()
    {
        var (response, log) = await LoginAsync(services =>
        {
            services.RemoveAll<ICurrentOrganizationAccessor>();
            services.AddScoped<ICurrentOrganizationAccessor>(_ => throw new IOException("Broken on purpose"));
        });

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal((LogEventLevel.Error, "500"), (log.Level, log.Properties["StatusCode"].ToString()));
    }

    private async Task<(HttpResponseMessage Response, LogEvent Log)> LoginAsync(Action<IServiceCollection>? configure = null)
    {
        var sink = new CollectingSink();
        var logger = new LoggerConfiguration().WriteTo.Sink(sink).CreateLogger();
        await using var host = await factory.WithWebHostBuilderAsync(builder => builder.ConfigureTestServices(services =>
        {
            services.Configure<RequestLoggingOptions>(options => options.Logger = logger);
            // The default uses the static logger, which other tests' hosts close when they stop
            services.AddSingleton(new DiagnosticContext(logger));
            configure?.Invoke(services);
        }));

        var client = host.CreateClient();
        client.DefaultRequestHeaders.Add("X-Correlation-Id", "request-log-test");
        var response = await client.PostAsJsonAsync(
            "/api/auth/login", new LoginRequest { Identifier = "nobody@example.com", Password = "Wrong-password-1" });

        return (response, Assert.Single(sink.Events));
    }

    private sealed class CollectingSink : ILogEventSink
    {
        public ConcurrentQueue<LogEvent> Events { get; } = new();

        public void Emit(LogEvent logEvent) => Events.Enqueue(logEvent);
    }
}
