namespace BoardingHouse.Domain.Common;

// Only built through Create, so a stored email is always trimmed, lower-cased and checked.
public sealed record EmailAddress
{
    public const int MaxLength = 255;

    public string Value { get; }

    private EmailAddress(string value) => Value = value;

    // Same check as ASP.NET Core's [EmailAddress] (FluentValidation's default): one '@', not at either end.
    // Not stricter than the request validators, so a request they accept never fails here.
    public static EmailAddress Create(string email)
    {
        var normalized = Normalize(email) ?? throw new DomainException("Email is required");
        var at = normalized.IndexOf('@');

        if (at <= 0 || at == normalized.Length - 1 || at != normalized.LastIndexOf('@'))
        {
            throw new DomainException("Email is invalid");
        }

        if (normalized.Length > MaxLength)
        {
            throw new DomainException($"Email exceeds {MaxLength} characters");
        }

        return new EmailAddress(normalized);
    }

    public static EmailAddress? CreateOptional(string? email) => string.IsNullOrWhiteSpace(email) ? null : Create(email);

    public string Masked => Mask(Value);

    public override string ToString() => Value;

    // For lookups by a value that is not stored (search input)
    public static string? Normalize(string? email) => string.IsNullOrWhiteSpace(email) ? null : email.Trim().ToLowerInvariant();

    // e.g. nguyenvana@gmail.com → ng***@gmail.com
    public static string Mask(string email)
    {
        var at = email.LastIndexOf('@');
        if (at <= 0)
        {
            return "***";
        }

        var visible = at <= 2 ? 1 : 2;
        return email.Substring(0, visible) + "***" + email.Substring(at);
    }
}
