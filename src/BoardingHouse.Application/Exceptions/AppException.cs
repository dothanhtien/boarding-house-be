namespace BoardingHouse.Application.Exceptions;

public enum AppErrorKind
{
    NotFound,
    Conflict,
    Validation,
    Unauthorized,
    Forbidden,
    Internal,
    TooManyRequests,
    BadGateway
}

public abstract class AppException(string message, AppErrorKind kind) : Exception(message)
{
    public AppErrorKind Kind { get; } = kind;

    /// <summary>Stable code a client can branch on instead of the message (<see cref="ErrorCodes"/>).</summary>
    public string? ErrorCode { get; init; }
}

public class AppNotFoundException(string message) : AppException(message, AppErrorKind.NotFound);

public class AppConflictException(string message) : AppException(message, AppErrorKind.Conflict);

public class AppValidationException(string message, IReadOnlyDictionary<string, string[]>? errors = null)
    : AppException(message, AppErrorKind.Validation)
{
    public IReadOnlyDictionary<string, string[]>? Errors { get; } = errors;
}

public class AppUnauthorizedException(string message) : AppException(message, AppErrorKind.Unauthorized);

public class AppForbiddenException(string message) : AppException(message, AppErrorKind.Forbidden);

public class AppInternalException(string message) : AppException(message, AppErrorKind.Internal);

public class AppTooManyRequestsException : AppException
{
    public AppTooManyRequestsException(string message, TimeSpan? retryAfter = null)
        : base(message, AppErrorKind.TooManyRequests)
    {
        RetryAfter = retryAfter;
        ErrorCode = ErrorCodes.RateLimited;
    }

    /// <summary>Sent as the <c>Retry-After</c> header when known.</summary>
    public TimeSpan? RetryAfter { get; }
}

public class AppBadGatewayException(string message) : AppException(message, AppErrorKind.BadGateway);
