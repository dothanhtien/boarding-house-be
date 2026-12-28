using BoardingHouse.Domain.Common;

namespace BoardingHouse.Infrastructure.Persistence.Listing;

public static class PhoneLikePattern
{
    private const int MinDigits = 3;

    public static string? Contains(string term)
    {
        if (!PhoneNumber.IsValid(term))
        {
            return null;
        }

        var normalized = PhoneNumber.Normalize(term)!;
        return normalized.TrimStart('+').Length >= MinDigits ? LikePattern.Contains(normalized) : null;
    }
}
