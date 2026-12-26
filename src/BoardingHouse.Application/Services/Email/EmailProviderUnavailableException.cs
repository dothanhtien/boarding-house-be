namespace BoardingHouse.Application.Services.Email;

public sealed class EmailProviderUnavailableException(string message, TimeSpan retryAfter, Exception innerException)
    : Exception(message, innerException)
{
    public TimeSpan RetryAfter { get; } = retryAfter;
}
