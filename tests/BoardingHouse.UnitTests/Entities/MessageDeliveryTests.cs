using BoardingHouse.Domain.Messaging;

namespace BoardingHouse.UnitTests.Entities;

public class MessageDeliveryTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);

    private static MessageEnvelope Envelope(string? redirectedTo = null) => new(
        MessageChannel.Email, MessageKind.EmailVerification, Guid.NewGuid(), "tenant@example.com",
        "no-reply@example.com", "Verify your email address", "<p>body</p>", MessageBodyFormat.Html, redirectedTo);

    [Fact]
    public void Sent_KeepsTheEnvelopeAndTheProviderId()
    {
        var envelope = Envelope("developer@example.com");

        var delivery = MessageDelivery.Sent(envelope, "<id@example.com>", Now.AddSeconds(-1), Now);

        Assert.Equal(MessageDeliveryStatus.Sent, delivery.Status);
        Assert.Equal(envelope.UserId, delivery.UserId);
        Assert.Equal("tenant@example.com", delivery.Recipient);
        Assert.Equal("developer@example.com", delivery.RedirectedTo);
        Assert.Equal("<p>body</p>", delivery.Body);
        Assert.Equal("<id@example.com>", delivery.ProviderMessageId);
        Assert.Equal(Now.AddSeconds(-1), delivery.AttemptedAt);
        Assert.Equal(Now, delivery.CreatedAt);
        Assert.Null(delivery.Error);
    }

    [Fact]
    public void Failed_TruncatesALongProviderError()
    {
        var delivery = MessageDelivery.Failed(Envelope(), new string('x', 5000), Now, Now);

        Assert.Equal(MessageDeliveryStatus.Failed, delivery.Status);
        Assert.Equal(MessageDelivery.ErrorMaxLength, delivery.Error!.Length);
        Assert.Null(delivery.ProviderMessageId);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void Failed_WithoutError_Throws(string error) =>
        Assert.Throws<ArgumentException>(() => MessageDelivery.Failed(Envelope(), error, Now, Now));

    [Fact]
    public void Simulated_IsNeverRedirected()
    {
        var delivery = MessageDelivery.Simulated(Envelope("developer@example.com"), Now, Now);

        Assert.Equal(MessageDeliveryStatus.Simulated, delivery.Status);
        Assert.Null(delivery.RedirectedTo);
    }

    [Fact]
    public void Create_WithoutRecipient_Throws() =>
        Assert.Throws<ArgumentException>(
            () => MessageDelivery.Sent(Envelope() with { Recipient = "" }, null, Now, Now));
}
