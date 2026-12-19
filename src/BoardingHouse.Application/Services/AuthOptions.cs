namespace BoardingHouse.Application.Services;

public class AuthOptions
{
    public const string SectionName = "Auth";

    /// <summary>Self-registered users with an email must open the link sent to it before they can log in with it.</summary>
    public bool RequireEmailVerification { get; init; } = true;
}
