using System.Net;
using BoardingHouse.Application.Services.Email;
using BoardingHouse.Domain.Notifications;

namespace BoardingHouse.Application.Services.Notifications;

public static class NotificationEmailTemplate
{
    public static OutgoingEmail Build(string address, Notification notification, string? link) =>
        new(address, notification.Title, Body(notification, link));

    private static string Body(Notification notification, string? link)
    {
        var content = notification.Content is { } text
            ? $"<p>{WebUtility.HtmlEncode(text).Replace("\n", "<br>")}</p>"
            : "";
        var button = link is not null
            ? $"""<p><a href="{WebUtility.HtmlEncode(link)}" style="display: inline-block; padding: 10px 20px; background: #2563eb; color: #ffffff; text-decoration: none; border-radius: 6px;">View details</a></p>"""
            : "";

        return $"""
            <!DOCTYPE html>
            <html>
            <body style="font-family: Arial, sans-serif; color: #1f2937; line-height: 1.5;">
              <h2 style="font-size: 18px;">{WebUtility.HtmlEncode(notification.Title)}</h2>
              {content}
              {button}
              <p style="color: #6b7280; font-size: 13px;">This is an automated email, please do not reply.</p>
            </body>
            </html>
            """;
    }
}
