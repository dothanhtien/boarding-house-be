namespace BoardingHouse.Application.Exceptions;

/// <summary>
/// Values of <c>extensions.errorCode</c> in error responses: part of the API contract, never renamed.
/// </summary>
public static class ErrorCodes
{
    public const string EmailNotVerified = "email_not_verified";
    public const string RateLimited = "rate_limited";
}
