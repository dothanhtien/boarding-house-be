using BoardingHouse.Application.Services.Email;
using BoardingHouse.Application.Services.EmailVerification;
using BoardingHouse.Domain.Messaging;

namespace BoardingHouse.UnitTests.Services.EmailVerification;

public class EmailVerificationTemplatesTests
{
    [Fact]
    public void Generate_GivesA43CharacterBase64UrlTokenAndItsSha256()
    {
        var (token, hash) = VerificationTokens.Generate();

        Assert.Matches("^[A-Za-z0-9_-]{43}$", token);
        Assert.Equal(VerificationTokens.Hash(token), hash);
        Assert.Matches("^[0-9a-f]{64}$", hash);
        Assert.NotEqual(token, VerificationTokens.Generate().Token);
    }

    [Theory]
    [InlineData("https://app.example.com/verify-email", "https://app.example.com/verify-email?token=abc")]
    [InlineData("https://app.example.com/auth?step=verify", "https://app.example.com/auth?step=verify&token=abc")]
    public void BuildLink_AppendsTheToken(string linkUrl, string expected) =>
        Assert.Equal(expected, EmailLinkLayout.BuildLink(linkUrl, "abc"));

    [Theory]
    [InlineData(MessageKind.EmailVerification, EmailVerificationTemplates.VerificationSubject)]
    [InlineData(MessageKind.EmailConfirmation, EmailVerificationTemplates.ConfirmationSubject)]
    public void Build_PutsTheLinkInTheButtonAndAsText(MessageKind kind, string subject)
    {
        var mail = EmailVerificationTemplates.Build(
            new VerificationEmail(Guid.NewGuid(), "user@test.com", "abc", kind), "https://app.test/verify?a=1&token=abc");

        Assert.Equal("user@test.com", mail.To);
        Assert.Equal(subject, mail.Subject);
        Assert.Equal(2, CountOf(mail.HtmlBody, "href=\"https://app.test/verify?a=1&amp;token=abc\""));
    }

    private static int CountOf(string text, string value) => text.Split(value).Length - 1;
}
