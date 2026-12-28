using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;

namespace BoardingHouse.UnitTests.Entities;

public class UserTests
{
    [Fact]
    public void Register_StoresNormalizedEmailAndPhone()
    {
        var user = User.Register(
            EmailAddress.Create(" User@Test.COM "), PhoneNumber.Create("+84 912.345.678"), "hash", "Nguyen Van A", SentinelActors.System);

        Assert.Equal(("user@test.com", "0912345678"), (user.Email, user.Phone));
        Assert.True(user.IsActive);
    }

    [Fact]
    public void Register_WithoutEmailAndPhone_Throws()
    {
        var ex = Assert.Throws<DomainException>(() => User.Register(null, null, "hash", "A", SentinelActors.System));

        Assert.Equal("A user must have an email or a phone", ex.Message);
    }

    [Fact]
    public void Register_BlankFullName_Throws()
    {
        Assert.Throws<DomainException>(() => User.Register(EmailAddress.Create("a@test.com"), null, "hash", " ", SentinelActors.System));
    }

    [Fact]
    public void ChangePhone_ClearingTheOnlyContact_Throws()
    {
        var user = User.Register(null, PhoneNumber.Create("0912345678"), "hash", "Tenant", SentinelActors.System);

        Assert.Throws<DomainException>(() => user.ChangePhone(null));
        Assert.Equal("0912345678", user.Phone);
    }

    [Fact]
    public void ChangePhone_ClearingWhenEmailExists_Clears()
    {
        var user = User.Register(EmailAddress.Create("a@test.com"), PhoneNumber.Create("0912345678"), "hash", "A", SentinelActors.System);

        user.ChangePhone(null);

        Assert.Null(user.Phone);
    }

    [Fact]
    public void RecordLogin_SetsLastLoginAt()
    {
        var user = User.Register(EmailAddress.Create("a@test.com"), null, "hash", "A", SentinelActors.System);
        var now = DateTimeOffset.UtcNow;

        user.RecordLogin(now);

        Assert.Equal(now, user.LastLoginAt);
    }

    [Fact]
    public void Register_RequiringVerificationWithAnEmail_AwaitsVerification()
    {
        var user = User.Register(
            EmailAddress.Create("user@test.com"), null, "hash", "A", SentinelActors.SelfRegistration,
            requireEmailVerification: true);

        Assert.True(user.EmailVerificationRequired);
        Assert.True(user.IsAwaitingEmailVerification);
    }

    [Fact]
    public void Register_RequiringVerificationWithoutAnEmail_HasNothingToVerify()
    {
        var user = User.Register(
            null, PhoneNumber.Create("0912345678"), "hash", "A", SentinelActors.SelfRegistration,
            requireEmailVerification: true);

        Assert.False(user.EmailVerificationRequired);
        Assert.False(user.IsAwaitingEmailVerification);
    }

    [Fact]
    public void Register_ByDefault_DoesNotRequireVerification() =>
        Assert.False(User.Register(EmailAddress.Create("user@test.com"), null, "hash", "A", SentinelActors.System)
            .EmailVerificationRequired);

    [Fact]
    public void VerifyEmail_KeepsTheFirstVerificationTime()
    {
        var user = User.Register(
            EmailAddress.Create("user@test.com"), null, "hash", "A", SentinelActors.SelfRegistration,
            requireEmailVerification: true);
        var first = new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);

        user.VerifyEmail(first);
        user.VerifyEmail(first.AddHours(1));

        Assert.Equal(first, user.EmailVerifiedAt);
        Assert.False(user.IsAwaitingEmailVerification);
    }

    [Fact]
    public void VerifyEmail_WithoutAnEmail_Throws()
    {
        var user = User.Register(null, PhoneNumber.Create("0912345678"), "hash", "A", SentinelActors.System);

        Assert.Throws<InvalidOperationException>(() => user.VerifyEmail(DateTimeOffset.UtcNow));
    }

    [Fact]
    public void ChangeEmail_ToAnotherAddress_DropsTheVerification()
    {
        var user = User.Register(
            EmailAddress.Create("user@test.com"), null, "hash", "A", SentinelActors.SelfRegistration,
            requireEmailVerification: true);
        user.VerifyEmail(DateTimeOffset.UtcNow);

        user.ChangeEmail(EmailAddress.Create("other@test.com"));

        Assert.Null(user.EmailVerifiedAt);
        Assert.True(user.IsAwaitingEmailVerification);
    }

    [Fact]
    public void ChangeEmail_ToTheSameAddress_KeepsTheVerification()
    {
        var user = User.Register(EmailAddress.Create("user@test.com"), null, "hash", "A", SentinelActors.System);
        var verifiedAt = new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);
        user.VerifyEmail(verifiedAt);

        user.ChangeEmail(EmailAddress.Create("USER@test.com"));

        Assert.Equal(verifiedAt, user.EmailVerifiedAt);
    }

    [Fact]
    public void ChangePassword_ReplacesTheHashAndRaisesPasswordChanged()
    {
        var user = User.Register(EmailAddress.Create("user@test.com"), null, "old-hash", "A", SentinelActors.System);
        var now = DateTimeOffset.UtcNow;

        user.ChangePassword("new-hash", now);

        Assert.Equal("new-hash", user.PasswordHash);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(now.ToUnixTimeMilliseconds()), user.PasswordChangedAt);
        Assert.Equal(now.ToUnixTimeMilliseconds(), user.PasswordVersion);
        Assert.Null(user.EmailVerifiedAt);
        var changed = Assert.IsType<PasswordChanged>(Assert.Single(user.PullDomainEvents()));
        Assert.Equal((user.Id, RevokedReason.PasswordChanged, now), (changed.UserId, changed.Reason, changed.ChangedAt));
    }

    [Fact]
    public void SetActive_RaisesUserDeactivated_OnlyWhenTheAccountWasActive()
    {
        var user = User.Register(EmailAddress.Create("user@test.com"), null, "hash", "A", SentinelActors.System);
        var now = DateTimeOffset.UtcNow;

        user.SetActive(true, now);
        Assert.Empty(user.PullDomainEvents());

        user.SetActive(false, now);
        Assert.Equal(new UserDeactivated(user.Id, now), Assert.Single(user.PullDomainEvents()));

        user.SetActive(false, now);
        user.SetActive(true, now);
        Assert.Empty(user.PullDomainEvents());
    }

    [Fact]
    public void ResetPassword_AlsoVerifiesTheEmail()
    {
        var user = User.Register(
            EmailAddress.Create("user@test.com"), null, "old-hash", "A", SentinelActors.System, requireEmailVerification: true);
        var now = DateTimeOffset.UtcNow;

        user.ResetPassword("new-hash", now);

        Assert.Equal(now, user.EmailVerifiedAt);
        Assert.False(user.IsAwaitingEmailVerification);
        Assert.Equal(RevokedReason.PasswordReset, Assert.IsType<PasswordChanged>(Assert.Single(user.PullDomainEvents())).Reason);
    }

    [Fact]
    public void ChangePassword_BlankHash_Throws()
    {
        var user = User.Register(EmailAddress.Create("user@test.com"), null, "old-hash", "A", SentinelActors.System);

        Assert.Throws<ArgumentException>(() => user.ChangePassword(" ", DateTimeOffset.UtcNow));
    }
}
