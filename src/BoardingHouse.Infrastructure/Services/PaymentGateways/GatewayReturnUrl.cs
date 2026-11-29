namespace BoardingHouse.Infrastructure.Services.PaymentGateways;

public static class GatewayReturnUrl
{
    public const string InvoiceIdParameter = "invoiceId";

    // The return URL is the same for every payment: the invoice id tells the frontend page which invoice to show again.
    // Gateways sign their own fields only (vnp_*, MoMo's fixed list), so it never takes part in a callback signature.
    // A "D" Guid needs no encoding.
    public static string For(string returnUrl, Guid invoiceId)
    {
        var (url, fragment) = SplitFragment(returnUrl);
        return $"{url}{QuerySeparator(url)}{InvoiceIdParameter}={invoiceId:D}{fragment}";
    }

    // The query must come before "#...": the browser never sends the fragment to the server
    private static (string Url, string Fragment) SplitFragment(string url)
    {
        var index = url.IndexOf('#');
        if (index < 0)
        {
            return (url, "");
        }

        return (url.Substring(0, index), url.Substring(index));
    }

    private static string QuerySeparator(string url)
    {
        if (!url.Contains('?'))
        {
            return "?";
        }

        return url.EndsWith('?') || url.EndsWith('&') ? "" : "&";
    }
}
