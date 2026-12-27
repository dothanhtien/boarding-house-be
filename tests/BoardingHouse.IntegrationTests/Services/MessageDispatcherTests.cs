using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BoardingHouse.Application.Services.Email;
using BoardingHouse.Application.Services.Messaging;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Messaging;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.IntegrationTests.Fixtures;

namespace BoardingHouse.IntegrationTests.Services;

public class MessageDispatcherTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private static readonly OutgoingEmail Email =
        new("tenant@example.com", "Verify your email address", "<a href=\"https://app.test/verify-email?token=abc\">Verify</a>");

    public async Task InitializeAsync() => await factory.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task SendEmailAsync_Smtp_SendsTheMailAndLogsItVerbatim()
    {
        var userId = await CreateUserAsync();

        var result = await SendAsync(factory, Email, userId);

        Assert.Equal(MessageDeliveryResult.Sent, result);
        var mail = Assert.Single(factory.Email.Sent);
        Assert.Equal(Email, mail);

        var delivery = Assert.Single(await ListDeliveriesAsync(factory));
        Assert.Equal(MessageDeliveryStatus.Sent, delivery.Status);
        Assert.Equal(MessageChannel.Email, delivery.Channel);
        Assert.Equal(MessageKind.EmailVerification, delivery.Kind);
        Assert.Equal(userId, delivery.UserId);
        Assert.Equal("tenant@example.com", delivery.Recipient);
        Assert.Equal("no-reply@boarding-house.test", delivery.Sender);
        Assert.Equal(Email.Subject, delivery.Subject);
        Assert.Equal(Email.HtmlBody, delivery.Body);
        Assert.Equal(MessageBodyFormat.Html, delivery.BodyFormat);
        Assert.NotNull(delivery.ProviderMessageId);
        Assert.Null(delivery.RedirectedTo);
        Assert.Null(delivery.Error);
    }

    [Fact]
    public async Task SendEmailAsync_ProviderRefuses_LogsTheFailureWithoutThrowing()
    {
        factory.Email.FailWith = new InvalidOperationException("5.7.8 Username and Password not accepted");

        var result = await SendAsync(factory, Email);

        Assert.Equal(MessageDeliveryResult.Failed("5.7.8 Username and Password not accepted"), result);
        var delivery = Assert.Single(await ListDeliveriesAsync(factory));
        Assert.Equal(MessageDeliveryStatus.Failed, delivery.Status);
        Assert.Equal("5.7.8 Username and Password not accepted", delivery.Error);
        Assert.Equal(Email.HtmlBody, delivery.Body);
    }

    [Fact]
    public async Task SendEmailAsync_RedirectAllTo_DeliversToThatInboxAndLogsTheRealRecipient()
    {
        await using var redirected = await factory.WithWebHostBuilderAsync(
            b => b.UseSetting("Email:RedirectAllTo", "developer@example.com"));

        var result = await SendAsync(redirected, Email);

        Assert.Equal(MessageDeliveryResult.Sent, result);
        var mail = Assert.Single(factory.Email.Sent);
        Assert.Equal("developer@example.com", mail.To);
        Assert.Equal("[DEV → tenant@example.com] Verify your email address", mail.Subject);
        Assert.Equal("tenant@example.com", mail.OriginalRecipient);
        Assert.Equal(Email.HtmlBody, mail.HtmlBody);

        var delivery = Assert.Single(await ListDeliveriesAsync(redirected));
        Assert.Equal("tenant@example.com", delivery.Recipient);
        Assert.Equal("developer@example.com", delivery.RedirectedTo);
        Assert.Equal(Email.Subject, delivery.Subject);
    }

    [Fact]
    public async Task SendEmailAsync_DryRun_LogsTheMailAsSimulatedWithoutSendingIt()
    {
        await using var dryRun = await factory.WithWebHostBuilderAsync(b =>
        {
            b.UseSetting("Email:Mode", "DryRun");
            b.UseSetting("Email:RedirectAllTo", "developer@example.com");
        });

        var first = await SendAsync(dryRun, Email);
        var second = await SendAsync(dryRun, Email);

        Assert.Equal(MessageDeliveryResult.Sent, first);
        Assert.Equal(MessageDeliveryResult.Sent, second);
        Assert.Empty(factory.Email.Sent);
        var deliveries = await ListDeliveriesAsync(dryRun);
        Assert.Equal(2, deliveries.Count);
        Assert.All(deliveries, d =>
        {
            Assert.Equal(MessageDeliveryStatus.Simulated, d.Status);
            Assert.Equal("tenant@example.com", d.Recipient);
            Assert.Null(d.RedirectedTo);
            Assert.Null(d.ProviderMessageId);
            Assert.Equal(Email.HtmlBody, d.Body);
        });
    }

    [Fact]
    public async Task SendEmailAsync_Disabled_NeitherSendsNorLogs()
    {
        await using var disabled = await factory.WithWebHostBuilderAsync(b => b.UseSetting("Email:Mode", "Disabled"));

        var result = await SendAsync(disabled, Email);

        Assert.Equal(MessageDeliveryResult.Disabled, result);
        Assert.Empty(factory.Email.Sent);
        Assert.Empty(await ListDeliveriesAsync(disabled));
    }

    private static async Task<MessageDeliveryResult> SendAsync(
        WebApplicationFactory<Program> host, OutgoingEmail email, Guid? userId = null)
    {
        using var scope = host.Services.CreateScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<IMessageDispatcher>();
        return await dispatcher.SendEmailAsync(email, MessageKind.EmailVerification, userId);
    }

    private static async Task<List<MessageDelivery>> ListDeliveriesAsync(WebApplicationFactory<Program> host)
    {
        using var scope = host.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await context.MessageDeliveries.AsNoTracking().OrderBy(d => d.CreatedAt).ToListAsync();
    }

    private async Task<Guid> CreateUserAsync()
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = TestEntities.New<User>(new
        {
            Email = "tenant@example.com", PasswordHash = "x", FullName = "Tenant", CreatedBy = Guid.NewGuid()
        });
        context.Users.Add(user);
        await context.SaveChangesAsync();
        return user.Id;
    }
}
