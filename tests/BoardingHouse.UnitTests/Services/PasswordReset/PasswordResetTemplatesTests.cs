using BoardingHouse.Application.Services.PasswordReset;

namespace BoardingHouse.UnitTests.Services.PasswordReset;

public class PasswordResetTemplatesTests
{
    [Fact]
    public void Build_PutsTheLinkInTheMail()
    {
        var mail = PasswordResetTemplates.Build("user@test.com", "https://app.test/reset-password", "abc");

        Assert.Equal("user@test.com", mail.To);
        Assert.Equal(PasswordResetTemplates.Subject, mail.Subject);
        Assert.Equal(2, CountOf(mail.HtmlBody, "href=\"https://app.test/reset-password?token=abc\""));
    }

    private static int CountOf(string text, string value) => text.Split(value).Length - 1;
}
