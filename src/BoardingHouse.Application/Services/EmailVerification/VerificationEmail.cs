using BoardingHouse.Domain.Messaging;

namespace BoardingHouse.Application.Services.EmailVerification;

public sealed record VerificationEmail(Guid UserId, string Address, string Token, MessageKind Kind);
