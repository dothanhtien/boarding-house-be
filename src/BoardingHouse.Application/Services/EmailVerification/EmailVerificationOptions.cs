namespace BoardingHouse.Application.Services.EmailVerification;

public class EmailVerificationOptions
{
    public const string SectionName = "EmailVerification";

    /// <summary>The frontend page that verifies the email; the API appends <c>?token=...</c>.</summary>
    public string LinkUrl { get; init; } = "";

    public EmailVerificationLimits Limits { get; init; } = new();

    public TimeSpan UnverifiedAccountRetention { get; init; } = TimeSpan.FromDays(7);
}

public class EmailVerificationLimits
{
    public TimeSpan ResendCooldown { get; init; } = TimeSpan.FromSeconds(60);

    public int DailyPerEmail { get; init; } = 5;

    public int HourlyPerIp { get; init; } = 20;
}
