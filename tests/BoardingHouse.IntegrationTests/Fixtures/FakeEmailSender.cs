using System.Collections.Concurrent;
using BoardingHouse.Application.Services.Email;

namespace BoardingHouse.IntegrationTests.Fixtures;

public class FakeEmailSender : IEmailSender
{
    private readonly ConcurrentQueue<OutgoingEmail> _sent = new();

    public IReadOnlyCollection<OutgoingEmail> Sent => _sent;

    /// <summary>Set to make every send throw it, as an SMTP server refusing the mail would.</summary>
    public Exception? FailWith { get; set; }

    public Task<string?> SendAsync(OutgoingEmail email, CancellationToken cancellationToken = default)
    {
        if (FailWith is not null)
        {
            throw FailWith;
        }

        _sent.Enqueue(email);
        return Task.FromResult<string?>($"{Guid.NewGuid():N}@fake.test");
    }

    public void Reset()
    {
        _sent.Clear();
        FailWith = null;
    }
}
