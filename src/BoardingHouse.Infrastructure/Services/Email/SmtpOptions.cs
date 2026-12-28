namespace BoardingHouse.Infrastructure.Services.Email;

public enum SmtpSecurity
{
    None,
    StartTls,
    SslOnConnect
}

public class SmtpOptions
{
    public const string SectionName = "Email:Smtp";

    public string Host { get; init; } = "";

    public int Port { get; init; } = 587;

    /// <summary>Empty: no authentication.</summary>
    public string? Username { get; init; }

    /// <summary>Environment variable / secret only, never in appsettings (Gmail: an App Password).</summary>
    public string? Password { get; init; }

    public SmtpSecurity Security { get; init; } = SmtpSecurity.StartTls;

    public bool Authenticates => !string.IsNullOrEmpty(Username);
}
