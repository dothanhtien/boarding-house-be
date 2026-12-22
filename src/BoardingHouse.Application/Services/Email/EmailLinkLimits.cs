namespace BoardingHouse.Application.Services.Email;

public class EmailLinkLimits
{
    public TimeSpan ResendCooldown { get; init; } = TimeSpan.FromSeconds(60);
    public int DailyPerEmail { get; init; } = 5;
    public int HourlyPerIp { get; init; } = 20;
}
