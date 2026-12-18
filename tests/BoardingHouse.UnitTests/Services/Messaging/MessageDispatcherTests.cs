using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services.Email;
using BoardingHouse.Application.Services.Messaging;
using BoardingHouse.Domain.Messaging;

namespace BoardingHouse.UnitTests.Services.Messaging;

// Modes and redirect run against a real database in IntegrationTests/Services/MessageDispatcherTests
public class MessageDispatcherTests
{
    private static readonly OutgoingEmail Email = new("tenant@example.com", "Subject", "<p>body</p>");

    private readonly Mock<IEmailSender> _emailSender = new();
    private readonly Mock<IMessageDeliveryRepository> _deliveries = new();
    private readonly Mock<IUnitOfWork> _unitOfWork = new();

    private MessageDispatcher CreateDispatcher(EmailMode mode = EmailMode.Smtp) => new(
        _emailSender.Object,
        _deliveries.Object,
        _unitOfWork.Object,
        Options.Create(new EmailOptions { Mode = mode, From = "no-reply@example.com" }),
        NullLogger<MessageDispatcher>.Instance);

    [Fact]
    public async Task SendEmailAsync_InsideATransaction_Throws()
    {
        _unitOfWork.SetupGet(u => u.HasActiveTransaction).Returns(true);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => CreateDispatcher().SendEmailAsync(Email, MessageKind.EmailVerification, null));

        _emailSender.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task SendEmailAsync_Disabled_TouchesNothing()
    {
        var result = await CreateDispatcher(EmailMode.Disabled).SendEmailAsync(Email, MessageKind.EmailVerification, null);

        Assert.Equal(MessageDeliveryResult.Disabled, result);
        _emailSender.VerifyNoOtherCalls();
        _deliveries.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task SendEmailAsync_LogWriteFails_StillReportsTheMailAsSentAndDiscardsTheLog()
    {
        _emailSender.Setup(s => s.SendAsync(Email, It.IsAny<CancellationToken>())).ReturnsAsync("<id@example.com>");
        _unitOfWork.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new PersistenceException("database is down", new TimeoutException()));

        var result = await CreateDispatcher().SendEmailAsync(Email, MessageKind.EmailVerification, null);

        Assert.Equal(MessageDeliveryResult.Sent, result);
        _unitOfWork.Verify(u => u.DiscardChanges(), Times.Once);
    }

    [Fact]
    public async Task SendEmailAsync_CallerCancelsAfterTheMailLeft_StillLogsIt()
    {
        using var cancellation = new CancellationTokenSource();
        _emailSender.Setup(s => s.SendAsync(Email, It.IsAny<CancellationToken>()))
            .ReturnsAsync("<id@example.com>")
            .Callback(cancellation.Cancel);

        await CreateDispatcher().SendEmailAsync(Email, MessageKind.EmailVerification, null, cancellation.Token);

        _deliveries.Verify(d => d.AddAsync(
            It.Is<MessageDelivery>(m => m.Status == MessageDeliveryStatus.Sent), CancellationToken.None), Times.Once);
        _unitOfWork.Verify(u => u.SaveChangesAsync(CancellationToken.None), Times.Once);
    }
}
