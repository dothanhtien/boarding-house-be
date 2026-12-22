using System.Net;

namespace BoardingHouse.Application.Services.Email;

public static class EmailLinkLayout
{
    public static string BuildLink(string linkUrl, string token) =>
        $"{linkUrl}{(linkUrl.Contains('?') ? '&' : '?')}token={Uri.EscapeDataString(token)}";

    public static string Body(string intro, string button, string link, string footer)
    {
        var href = WebUtility.HtmlEncode(link);
        return $"""
            <!DOCTYPE html>
            <html>
            <body style="font-family: Arial, sans-serif; color: #1f2937; line-height: 1.5;">
              <p>Hello,</p>
              <p>{WebUtility.HtmlEncode(intro)}</p>
              <p><a href="{href}" style="display: inline-block; padding: 10px 20px; background: #2563eb; color: #ffffff; text-decoration: none; border-radius: 6px;">{WebUtility.HtmlEncode(button)}</a></p>
              <p>If the button does not work, open this link:<br><a href="{href}">{href}</a></p>
              <p>{WebUtility.HtmlEncode(footer)}</p>
            </body>
            </html>
            """;
    }
}
