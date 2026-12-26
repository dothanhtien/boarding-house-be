using BoardingHouse.Application.Services.MeterReadings;

namespace BoardingHouse.IntegrationTests.Fixtures;

public class FakeMeterReadingRecognizer : IMeterReadingRecognizer
{
    private int _calls;

    public RecognizedMeterReading? Result { get; set; }
    public MeterFrame? LastFrame { get; private set; }
    public int Calls => _calls;

    public Task<RecognizedMeterReading?> RecognizeAsync(
        Stream image, MeterFrame frame, CancellationToken cancellationToken = default)
    {
        LastFrame = frame;
        Interlocked.Increment(ref _calls);
        return Task.FromResult(Result);
    }

    public void Reset()
    {
        Result = null;
        LastFrame = null;
        _calls = 0;
    }
}
