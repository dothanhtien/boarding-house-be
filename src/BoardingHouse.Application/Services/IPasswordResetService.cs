using BoardingHouse.Application.DTOs.Auth;

namespace BoardingHouse.Application.Services;

public interface IPasswordResetService
{
    /// <summary>
    /// Queues the link mail once the limits passed; the same answer whether the email has an account or not.
    /// </summary>
    Task RequestAsync(ForgotPasswordRequest request, string? ipAddress, CancellationToken cancellationToken = default);

    Task ResetAsync(ResetPasswordRequest request, CancellationToken cancellationToken = default);
}
