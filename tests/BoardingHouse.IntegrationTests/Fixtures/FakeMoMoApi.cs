using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace BoardingHouse.IntegrationTests.Fixtures;

public enum FakeMoMoMode
{
    Accept,
    Refuse,
    Timeout
}

// Stands in for MoMo's create-order API: integration tests never call the sandbox
public class FakeMoMoApi
{
    public const int RefusedResultCode = 13;

    public FakeMoMoMode Mode { get; set; } = FakeMoMoMode.Accept;
    public ConcurrentQueue<string> RequestBodies { get; } = new();

    public static string PayUrlOf(string orderId) => $"https://test-payment.momo.vn/v2/gateway/pay?t={orderId}";

    public void Reset()
    {
        Mode = FakeMoMoMode.Accept;
        RequestBodies.Clear();
    }

    // A new handler each time: the HttpClient factory disposes the handlers it rotates out
    public HttpMessageHandler CreateHandler() => new Handler(this);

    private sealed class Handler(FakeMoMoApi api) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            api.RequestBodies.Enqueue(body);

            using var json = JsonDocument.Parse(body);
            var orderId = json.RootElement.GetProperty("orderId").GetString()!;

            return api.Mode switch
            {
                FakeMoMoMode.Timeout => throw new TaskCanceledException("Simulated MoMo timeout", new TimeoutException()),
                FakeMoMoMode.Refuse => new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new
                    {
                        orderId, resultCode = RefusedResultCode, message = "Merchant authentication failed."
                    })
                },
                _ => new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new
                    {
                        orderId, resultCode = 0, message = "Successful.", payUrl = PayUrlOf(orderId)
                    })
                }
            };
        }
    }
}
