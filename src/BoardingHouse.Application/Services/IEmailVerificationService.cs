using BoardingHouse.Application.DTOs.Auth;
using BoardingHouse.Application.Services.EmailVerification;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Messaging;

namespace BoardingHouse.Application.Services;

public interface IEmailVerificationService
{
    /// <summary>
    /// Issues (or replaces) the user's link with the caller's unit of work: commit, then send what it returns.
    /// Null when there is nothing to send (no email, or already verified).
    /// </summary>
    Task<VerificationEmail?> StageAsync(User user, MessageKind kind, CancellationToken cancellationToken = default);

    /// <summary>
    /// Hands the link to <see cref="Jobs.SendVerificationEmailJob"/>, after the commit, so the request does not wait
    /// for SMTP. The job issues a new token: the raw token must not land in the job storage, which keeps arguments
    /// as-is.
    /// </summary>
    void Queue(VerificationEmail email);

    /// <summary>
    /// After registration: skipped, without failing the registration, once the per-address or per-IP limit is reached.
    /// </summary>
    Task QueueAfterRegistrationAsync(VerificationEmail email, string? ipAddress, CancellationToken cancellationToken = default);

    Task SendAsync(VerificationEmail email, CancellationToken cancellationToken = default);

    Task VerifyAsync(VerifyEmailRequest request, CancellationToken cancellationToken = default);

    Task ResendAsync(ResendVerificationEmailRequest request, string? ipAddress, CancellationToken cancellationToken = default);
}
