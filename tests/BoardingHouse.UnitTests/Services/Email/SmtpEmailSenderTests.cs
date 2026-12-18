using MailKit.Security;
using MimeKit;
using BoardingHouse.Application.Services.Email;
using BoardingHouse.Application.Services.Messaging;
using BoardingHouse.Infrastructure.Services.Email;

namespace BoardingHouse.UnitTests.Services.Email;

public class SmtpEmailSenderTests
{
    private static readonly EmailOptions Options = new()
    {
        Mode = EmailMode.Smtp, From = "no-reply@boarding-house.example", FromName = "Boarding House"
    };

    [Fact]
    public void BuildMessage_SetsSenderRecipientAndAMessageIdOnTheSenderDomain()
    {
        var message = SmtpEmailSender.BuildMessage(new OutgoingEmail("tenant@example.com", "Subject", "<p>body</p>"), Options);

        var from = Assert.IsType<MailboxAddress>(Assert.Single(message.From));
        Assert.Equal("Boarding House", from.Name);
        Assert.Equal("no-reply@boarding-house.example", from.Address);
        Assert.Equal("tenant@example.com", Assert.IsType<MailboxAddress>(Assert.Single(message.To)).Address);
        Assert.Equal("Subject", message.Subject);
        Assert.Equal("<p>body</p>", message.HtmlBody);
        Assert.EndsWith("@boarding-house.example", message.MessageId);
        Assert.False(message.Headers.Contains(SmtpEmailSender.OriginalRecipientHeader));
    }

    [Fact]
    public void BuildMessage_Redirected_CarriesTheOriginalRecipient()
    {
        var email = new OutgoingEmail("developer@example.com", "[DEV → tenant@example.com] Subject", "<p>body</p>")
        {
            OriginalRecipient = "tenant@example.com"
        };

        var message = SmtpEmailSender.BuildMessage(email, Options);

        Assert.Equal("tenant@example.com", message.Headers[SmtpEmailSender.OriginalRecipientHeader]);
    }

    [Theory]
    [InlineData(SmtpSecurity.None, SecureSocketOptions.None)]
    [InlineData(SmtpSecurity.StartTls, SecureSocketOptions.StartTls)]
    [InlineData(SmtpSecurity.SslOnConnect, SecureSocketOptions.SslOnConnect)]
    public void ToSocketOptions_MapsEverySecurityMode(SmtpSecurity security, SecureSocketOptions expected) =>
        Assert.Equal(expected, SmtpEmailSender.ToSocketOptions(security));
}
