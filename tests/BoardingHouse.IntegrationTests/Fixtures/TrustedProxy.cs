using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace BoardingHouse.IntegrationTests.Fixtures;

// Stands in for Traefik: a host that trusts the proxy network, and requests that look forwarded by a proxy.
public static class TrustedProxy
{
    public const string Network = "10.0.0.0/8";
    public const string Ip = "10.0.1.5";
    public const string RemoteIpHeader = "X-Test-Remote-Ip";

    public static Task<WebApplicationFactory<Program>> WithTrustedProxyAsync(
        this PostgresApiFactory factory, Action<IWebHostBuilder>? configuration = null) =>
        factory.WithWebHostBuilderAsync(builder =>
        {
            builder.UseSetting("ForwardedHeaders:KnownNetworks:0", Network);
            builder.ConfigureTestServices(services =>
                services.AddTransient<IStartupFilter, RemoteIpFromHeaderStartupFilter>());
            configuration?.Invoke(builder);
        });

    // The headers of a request that reached the API from remoteIp (the proxy by default) carrying X-Forwarded-For.
    public static void ForwardedFor(this HttpRequestHeaders headers, string forwardedFor, string remoteIp = Ip)
    {
        headers.Add(RemoteIpHeader, remoteIp);
        headers.Add("X-Forwarded-For", forwardedFor);
    }

    // TestServer has no TCP peer: the header stands in for the address the connection came from. Startup filters run
    // before Program.cs's pipeline, so before UseForwardedHeaders.
    private sealed class RemoteIpFromHeaderStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                if (context.Request.Headers.TryGetValue(RemoteIpHeader, out var remoteIp))
                {
                    context.Connection.RemoteIpAddress = IPAddress.Parse(remoteIp.ToString());
                }

                return nextMiddleware(context);
            });

            next(app);
        };
    }
}
