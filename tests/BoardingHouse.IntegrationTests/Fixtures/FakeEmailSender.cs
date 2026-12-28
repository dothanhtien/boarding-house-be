using System.Collections.Concurrent;
using BoardingHouse.Application.Services.Email;

namespace BoardingHouse.IntegrationTests.Fixtures;

public class FakeEmailSender : IEmailSender
{
    private readonly ConcurrentQueue<OutgoingEmail> _sent = new();

    public IReadOnlyCollection<OutgoingEmail> Sent => _sent;

    /// <summary>Set to make every send throw it, as an SMTP server refusing the mail would.</summary>
    public Exception? FailWith { get; set; }

    /// <summary>Runs while a mail is on its way out, before it succeeds or fails.</summary>
    public Func<Task>? DuringSend { get; set; }

    public async Task<string?> SendAsync(OutgoingEmail email, CancellationToken cancellationToken = default)
    {
        if (DuringSend is not null)
        {
            await DuringSend();
        }

        if (FailWith is not null)
        {
            throw FailWith;
        }

        _sent.Enqueue(email);
        return $"{Guid.NewGuid():N}@fake.test";
    }

    public void Reset()
    {
        _sent.Clear();
        FailWith = null;
        DuringSend = null;
    }
}
