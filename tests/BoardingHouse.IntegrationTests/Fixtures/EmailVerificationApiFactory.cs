using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using BoardingHouse.Application.Services.Email;

namespace BoardingHouse.IntegrationTests.Fixtures;

// Self-registration with Auth:RequireEmailVerification on
public partial class EmailVerificationApiFactory : PostgresApiFactory
{
    public const string LinkUrl = "https://app.test/verify-email";

    public static readonly TimeSpan ShortCooldown = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan PastShortCooldown = TimeSpan.FromSeconds(1.2);

    public Task<WebApplicationFactory<Program>> WithCooldownAsync(TimeSpan cooldown) =>
        WithWebHostBuilderAsync(b => b.UseSetting("EmailVerification:Limits:ResendCooldown", cooldown.ToString()));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Auth:RequireEmailVerification", "true");
    }

    public static string TokenIn(OutgoingEmail email) => TokenIn(email.HtmlBody);

    public static string TokenIn(string body) => TokenPattern().Match(body) is { Success: true } match
        ? match.Groups[1].Value
        : throw new InvalidOperationException("The mail holds no verification link");

    [GeneratedRegex(@"verify-email\?token=([A-Za-z0-9_-]{43})")]
    private static partial Regex TokenPattern();
}
