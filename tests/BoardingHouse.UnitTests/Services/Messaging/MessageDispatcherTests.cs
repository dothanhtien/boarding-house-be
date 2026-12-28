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
    public async Task SendEmailAsync_WithUnsavedChanges_Throws()
    {
        _unitOfWork.SetupGet(u => u.HasPendingChanges).Returns(true);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => CreateDispatcher().SendEmailAsync(Email, MessageKind.EmailVerification, null));

        _emailSender.VerifyNoOtherCalls();
        _unitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SendEmailAsync_ProviderErrorWithoutMessage_LogsTheExceptionType()
    {
        _emailSender.Setup(s => s.SendAsync(Email, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new EmptyMessageException());

        var result = await CreateDispatcher().SendEmailAsync(Email, MessageKind.EmailVerification, null);

        Assert.Equal(MessageDeliveryResult.Failed(nameof(EmptyMessageException)), result);
        _deliveries.Verify(d => d.AddAsync(
            It.Is<MessageDelivery>(m => m.Status == MessageDeliveryStatus.Failed && m.Error == nameof(EmptyMessageException)),
            CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task SendEmailAsync_ProviderUnavailable_LogsTheFailureAndTellsTheCaller()
    {
        _emailSender.Setup(s => s.SendAsync(Email, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new EmailProviderUnavailableException("4.7.0 Try again later", TimeSpan.FromMinutes(15), new IOException()));

        var result = await CreateDispatcher().SendEmailAsync(Email, MessageKind.EmailVerification, null);

        Assert.Equal(MessageDeliveryResult.ProviderUnavailable("4.7.0 Try again later", TimeSpan.FromMinutes(15)), result);
        _deliveries.Verify(d => d.AddAsync(
            It.Is<MessageDelivery>(m => m.Status == MessageDeliveryStatus.Failed), CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task SendEmailAsync_CancelledDuringTheSend_LogsAnUnknownDeliveryAndRethrows()
    {
        _emailSender.Setup(s => s.SendAsync(Email, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException());

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => CreateDispatcher().SendEmailAsync(Email, MessageKind.EmailVerification, null));

        _deliveries.Verify(d => d.AddAsync(
            It.Is<MessageDelivery>(m =>
                m.Status == MessageDeliveryStatus.Failed && m.Error == MessageDispatcher.CancelledError),
            CancellationToken.None), Times.Once);
        _unitOfWork.Verify(u => u.SaveChangesAsync(CancellationToken.None), Times.Once);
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
    public async Task SendEmailAsync_DryRunLogWriteFails_ReportsFailed()
    {
        _unitOfWork.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new PersistenceException("database is down", new TimeoutException()));

        var result = await CreateDispatcher(EmailMode.DryRun).SendEmailAsync(Email, MessageKind.EmailVerification, null);

        Assert.Equal(MessageDeliveryResult.Failed(MessageDispatcher.LogFailedError), result);
        _emailSender.VerifyNoOtherCalls();
        _unitOfWork.Verify(u => u.DiscardChanges(), Times.Once);
    }

    [Fact]
    public async Task SendEmailAsync_CallerCancelsAfterTheMailLeft_StillLogsIt()
    {
        using var cancellation = new CancellationTokenSource();
        _emailSender.Setup(s => s.SendAsync(Email, It.IsAny<CancellationToken>()))
            .ReturnsAsync("<id@example.com>")
            .Callback(cancellation.Cancel);

        await CreateDispatcher().SendEmailAsync(Email, MessageKind.EmailVerification, null, cancellationToken: cancellation.Token);

        _deliveries.Verify(d => d.AddAsync(
            It.Is<MessageDelivery>(m => m.Status == MessageDeliveryStatus.Sent), CancellationToken.None), Times.Once);
        _unitOfWork.Verify(u => u.SaveChangesAsync(CancellationToken.None), Times.Once);
    }

    private sealed class EmptyMessageException() : Exception(" ");
}
