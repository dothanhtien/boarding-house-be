namespace BoardingHouse.Infrastructure.Services.Email;

public static class FrontendLinkUrl
{
    /// <summary>
    /// Absolute <c>https</c> URL (<c>http</c> only on localhost), without a fragment: the API appends <c>?token=</c>.
    /// </summary>
    public static bool IsValid(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback))
        && string.IsNullOrEmpty(uri.Fragment);
}
