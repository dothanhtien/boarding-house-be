namespace BoardingHouse.Application.Services;

public class AuthOptions
{
    public const string SectionName = "Auth";

    /// <summary>Self-registered users with an email must open the link sent to it before they can log in with it.</summary>
    public bool RequireEmailVerification { get; init; } = true;

    public LoginLimits LoginLimits { get; init; } = new();
}

public class LoginLimits
{
    public int FailuresPerIdentifier { get; init; } = 5;
    public int FailuresPerIp { get; init; } = 20;
    public TimeSpan Window { get; init; } = TimeSpan.FromMinutes(15);
}
