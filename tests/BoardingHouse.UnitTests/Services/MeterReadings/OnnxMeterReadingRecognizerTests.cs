using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Services.MeterReadings;
using BoardingHouse.Infrastructure.Services.MeterReadings;
using SkiaSharp;

namespace BoardingHouse.UnitTests.Services.MeterReadings;

public sealed class OnnxMeterReadingRecognizerTests : IDisposable
{
    private static readonly string CounterPath =
        Path.Combine(AppContext.BaseDirectory, "Services", "MeterReadings", "counter-012345.webp");

    private readonly OnnxMeterReadingRecognizer _recognizer = new();

    public void Dispose() => _recognizer.Dispose();

    // Runs the real model: fails when the model file or the native libraries are missing from the output
    [Fact]
    public async Task RecognizeAsync_FrameCoversTheWholePhoto_ReadsTheDigits()
    {
        await using var image = File.OpenRead(CounterPath);

        var reading = await _recognizer.RecognizeAsync(image, new MeterFrame(0, 0, 300, 60));

        Assert.Equal(new RecognizedMeterReading(12345, IsReliable: true), reading);
    }

    // EXIF orientation, and how the camera stored the pixels of a photo that a viewer shows upright
    [Theory]
    [InlineData(1, 0)]
    [InlineData(3, 180)]
    [InlineData(6, 270)]
    [InlineData(8, 90)]
    public async Task RecognizeAsync_WholeMeterPhoto_ReadsTheFrameAsAViewerShowsIt(byte orientation, int storedRotation)
    {
        var reading = await _recognizer.RecognizeAsync(
            MeterPhoto(orientation, storedRotation), new MeterFrame(250, 700, 300, 60));

        Assert.Equal(new RecognizedMeterReading(12345, IsReliable: true), reading);
    }

    [Fact]
    public async Task RecognizeAsync_ModelFailedToLoadOnce_LoadsItAgainForTheNextPhoto()
    {
        var modelPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.onnx");
        using var recognizer = new OnnxMeterReadingRecognizer(modelPath);
        var frame = new MeterFrame(0, 0, 300, 60);
        try
        {
            await using var firstPhoto = File.OpenRead(CounterPath);
            await Assert.ThrowsAnyAsync<Exception>(() => recognizer.RecognizeAsync(firstPhoto, frame));

            File.Copy(OnnxMeterReadingRecognizer.DefaultModelPath, modelPath);
            await using var secondPhoto = File.OpenRead(CounterPath);
            var reading = await recognizer.RecognizeAsync(secondPhoto, frame);

            Assert.Equal(new RecognizedMeterReading(12345, IsReliable: true), reading);
        }
        finally
        {
            File.Delete(modelPath);
        }
    }

    [Fact]
    public async Task RecognizeAsync_QueueFull_RejectsUntilAWaitingPhotoLeaves()
    {
        var frame = new MeterFrame(0, 0, 300, 60);
        using var gate = new ManualResetEventSlim();
        using var bothReading = new CountdownEvent(2);
        using var cancellation = new CancellationTokenSource();
        var reading = Enumerable.Range(0, 2)
            .Select(_ => Task.Run(() => _recognizer.RecognizeAsync(new GatedStream(gate, bothReading), frame)))
            .ToList();
        try
        {
            Assert.True(bothReading.Wait(TimeSpan.FromSeconds(30)));
            var waiting = Enumerable.Range(0, OnnxMeterReadingRecognizer.MaxPendingPhotos - 2)
                .Select(_ => _recognizer.RecognizeAsync(BlankImage(300, 60), frame, cancellation.Token))
                .ToList();

            var exception = await Assert.ThrowsAsync<AppTooManyRequestsException>(
                () => _recognizer.RecognizeAsync(BlankImage(300, 60), frame));
            Assert.NotNull(exception.RetryAfter);

            await cancellation.CancelAsync();
            foreach (var photo in waiting)
            {
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => photo);
            }

            var afterwards = _recognizer.RecognizeAsync(BlankImage(300, 60), frame);
            gate.Set();
            Assert.Null(await afterwards);
        }
        finally
        {
            gate.Set();
            await Task.WhenAll(reading);
        }
    }

    [Fact]
    public async Task RecognizeAsync_BlankImage_ReturnsNull()
    {
        Assert.Null(await _recognizer.RecognizeAsync(BlankImage(300, 60), new MeterFrame(0, 0, 300, 60)));
    }

    [Theory]
    [InlineData(0, 0, 400, 300)]
    [InlineData(0, 0, 1600, 100)]
    [InlineData(1600, 0, 300, 60)]
    [InlineData(1600, 400, 300, 60)]
    [InlineData(int.MaxValue, int.MaxValue, int.MaxValue, int.MaxValue)]
    public async Task RecognizeAsync_FrameIsNotARowOfDigits_ReturnsNull(int x, int y, int width, int height)
    {
        Assert.Null(await _recognizer.RecognizeAsync(BlankImage(1600, 400), new MeterFrame(x, y, width, height)));
    }

    [Fact]
    public async Task RecognizeAsync_TooManyPixels_ReturnsNull()
    {
        Assert.Null(await _recognizer.RecognizeAsync(BlankImage(8000, 2001), new MeterFrame(0, 0, 300, 60)));
    }

    [Fact]
    public async Task RecognizeAsync_NotAnImage_ReturnsNull()
    {
        Assert.Null(await _recognizer.RecognizeAsync(new MemoryStream("not an image"u8.ToArray()), new MeterFrame(0, 0, 300, 60)));
    }

    [Fact]
    public void Vote_FourReliableReadsAgree_IsReliable()
    {
        var reading = OnnxMeterReadingRecognizer.Vote(
            [("00527", 0.95f), ("00527", 0.95f), ("00527", 0.95f), ("00527", 0.95f), ("0527", 0.99f)]);

        Assert.Equal(new RecognizedMeterReading(527, IsReliable: true), reading);
    }

    [Fact]
    public void Vote_AgreeOnALowScore_IsNotReliable()
    {
        var reading = OnnxMeterReadingRecognizer.Vote(Enumerable.Repeat(("00527", 0.8f), 5).ToList());

        Assert.Equal(new RecognizedMeterReading(527, IsReliable: false), reading);
    }

    [Fact]
    public void Vote_OnlyThreeAgree_IsNotReliable()
    {
        var reading = OnnxMeterReadingRecognizer.Vote(
            [("00527", 0.99f), ("00527", 0.99f), ("00527", 0.99f), ("0527", 0.99f), ("0527", 0.99f)]);

        Assert.Equal(new RecognizedMeterReading(527, IsReliable: false), reading);
    }

    [Fact]
    public void Vote_NoMajority_ReturnsNull()
    {
        Assert.Null(OnnxMeterReadingRecognizer.Vote(
            [("00527", 0.99f), ("00527", 0.99f), ("0527", 0.99f), ("0527", 0.99f), ("527", 0.99f)]));
    }

    [Theory]
    [InlineData("")]
    [InlineData("52")]
    [InlineData("0123456789")]
    public void Vote_NotTheLengthOfACounter_ReturnsNull(string digits)
    {
        Assert.Null(OnnxMeterReadingRecognizer.Vote(Enumerable.Repeat((digits, 1f), 5).ToList()));
    }

    private static MemoryStream MeterPhoto(byte orientation, int storedRotation)
    {
        const int width = 900, height = 1200;
        var sideways = storedRotation is 90 or 270;
        using var stored = new SKBitmap(sideways ? height : width, sideways ? width : height);
        using (var canvas = new SKCanvas(stored))
        using (var counter = SKBitmap.Decode(CounterPath))
        {
            canvas.Clear(SKColors.LightGray);
            canvas.Translate(stored.Width / 2f, stored.Height / 2f);
            canvas.RotateDegrees(storedRotation);
            canvas.Translate(-width / 2f, -height / 2f);
            canvas.DrawBitmap(counter, 250, 700);
        }

        using var jpeg = stored.Encode(SKEncodedImageFormat.Jpeg, 95);
        var bytes = jpeg.ToArray();
        // An EXIF segment holding only the orientation tag, right after the JPEG start marker
        byte[] exif =
        [
            0xFF, 0xE1, 0, 34, .. "Exif\0\0MM\0*"u8, 0, 0, 0, 8, 0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, orientation, 0, 0,
            0, 0, 0, 0
        ];
        return new MemoryStream([.. bytes[..2], .. exif, .. bytes[2..]]);
    }

    private static MemoryStream BlankImage(int width, int height)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Gray8));
        var image = new MemoryStream();
        bitmap.Encode(image, SKEncodedImageFormat.Png, 100);
        image.Position = 0;
        return image;
    }

    // Holds a reading slot until the gate opens
    private sealed class GatedStream(ManualResetEventSlim gate, CountdownEvent reading) : MemoryStream("not an image"u8.ToArray())
    {
        private int _started;

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (Interlocked.Exchange(ref _started, 1) == 0)
            {
                reading.Signal();
            }

            gate.Wait();
            return base.Read(buffer, offset, count);
        }
    }
}
