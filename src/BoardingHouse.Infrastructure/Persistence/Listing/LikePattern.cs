namespace BoardingHouse.Infrastructure.Persistence.Listing;

public static class LikePattern
{
    /// <summary>
    /// Always pass it as the 3rd argument of <c>EF.Functions.ILike</c>: Npgsql's 2-argument overload emits
    /// <c>ESCAPE ''</c> (no escaping), so the pattern of <see cref="Contains"/> would not match literally.
    /// </summary>
    public const string EscapeCharacter = "\\";

    /// <summary>"Contains" pattern that matches the user's %, _ and \ literally.</summary>
    public static string Contains(string value) =>
        $"%{value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_")}%";
}
