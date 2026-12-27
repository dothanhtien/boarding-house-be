using System.Net;
using BoardingHouse.Application.Services.Email;
using BoardingHouse.Domain.Notifications;

namespace BoardingHouse.Application.Services.Notifications;

public static class NotificationEmailTemplate
{
    public static OutgoingEmail Build(string address, Notification notification) =>
        new(address, notification.Title, Body(notification));

    private static string Body(Notification notification)
    {
        var content = notification.Content is { } text
            ? $"<p>{WebUtility.HtmlEncode(text).Replace("\n", "<br>")}</p>"
            : "";

        return $"""
            <!DOCTYPE html>
            <html>
            <body style="font-family: Arial, sans-serif; color: #1f2937; line-height: 1.5;">
              <h2 style="font-size: 18px;">{WebUtility.HtmlEncode(notification.Title)}</h2>
              {content}
              <p style="color: #6b7280; font-size: 13px;">This is an automated email, please do not reply.</p>
            </body>
            </html>
            """;
    }
}
