namespace BoardingHouse.Application.Services.Email;

public sealed class EmailQuotaExceededException(string message, Exception innerException)
    : Exception(message, innerException);
