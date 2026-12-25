namespace BoardingHouse.Application.Services;

public class AuthOptions
{
    public const string SectionName = "Auth";

    /// <summary>
    /// Self-registered users with an email must open the link sent to it before they can log in with it.
    /// </summary>
    public bool RequireEmailVerification { get; init; } = true;

    public TimeSpan RefreshTokenReuseGracePeriod { get; init; } = TimeSpan.FromSeconds(30);

    public LoginLimits LoginLimits { get; init; } = new();
}

// Per identifier from one IP stays low: it only blocks that IP. Per identifier from every IP blocks the owner
// everywhere so it stays high enough that a stranger cannot lock someone out with a few wrong passwords
public class LoginLimits
{
    public int FailuresPerIdentifierFromIp { get; init; } = 5;
    public int FailuresPerIdentifier { get; init; } = 50;
    public int FailuresPerIp { get; init; } = 20;
    public TimeSpan Window { get; init; } = TimeSpan.FromMinutes(15);
}
