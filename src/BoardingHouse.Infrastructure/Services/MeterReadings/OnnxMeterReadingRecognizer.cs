using System.Globalization;
using System.Text;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Services.MeterReadings;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using SkiaSharp;

namespace BoardingHouse.Infrastructure.Services.MeterReadings;

/// <summary>
/// Runs the PP-OCRv6 small text recognizer (Apache-2.0) in process, on the digits only. There is no text detection:
/// it picks serial numbers and lets the decimal digit in, so the client says where the counter is.
/// </summary>
public sealed class OnnxMeterReadingRecognizer(string modelPath) : IMeterReadingRecognizer, IDisposable
{
    public static readonly string DefaultModelPath =
        Path.Combine(AppContext.BaseDirectory, "Services", "MeterReadings", "Models", "PP-OCRv6_rec_small.onnx");

    // Being read or waiting. The per-user limit lets everything through while Redis is down, so the queue has its own
    public const int MaxPendingPhotos = 20;

    private static readonly TimeSpan BusyRetryAfter = TimeSpan.FromSeconds(10);

    // Characters of the model's dictionary; 0 is the CTC blank
    private const int BlankClass = 0;
    private const int ZeroDigitClass = 33;

    private const int InputHeight = 48;
    private const int MinInputWidth = 320;

    private const int MinDigits = 3;
    private const int MaxDigits = 9;

    // Outside these the frame does not hold a single row of digits
    private const float MinAspectRatio = 2f;
    private const float MaxAspectRatio = 15f;

    // Checked on the header, before decoding: a small file can declare an image that fills the memory
    private const int MaxPixels = 16_000_000;

    private const int MinAgreeingReads = 3;
    private const int MinReliableReads = 4;
    private const float MinReliableScore = 0.9f;

    // Fractions cut from each side. A digit that is really there is read the same every time; a glare or a frame edge
    // is not
    private static readonly (float Horizontal, float Vertical)[] Trims =
        [(0f, 0f), (0.02f, 0f), (0.04f, 0f), (0f, 0.06f), (0.02f, 0.1f)];

    private static readonly SKEncodedImageFormat[] AllowedFormats =
        [SKEncodedImageFormat.Jpeg, SKEncodedImageFormat.Png, SKEncodedImageFormat.Webp];

    // Loaded by the first photo, not by every host that registers it. Not a Lazy: it would keep a failed load (such as
    // a short lack of memory) and fail every later photo
    private InferenceSession? _session;
    private readonly Lock _sessionLock = new();

    // Keeps photos sent at the same time from taking every core and the container's memory
    private readonly SemaphoreSlim _slots = new(2, 2);
    private int _pendingPhotos;

    public OnnxMeterReadingRecognizer() : this(DefaultModelPath)
    {
    }

    public async Task<RecognizedMeterReading?> RecognizeAsync(
        Stream image, MeterFrame frame, CancellationToken cancellationToken = default)
    {
        try
        {
            if (Interlocked.Increment(ref _pendingPhotos) > MaxPendingPhotos)
            {
                throw new AppTooManyRequestsException("Too many meter photos, please try again later", BusyRetryAfter);
            }

            return await ReadInSlotAsync(image, frame, cancellationToken);
        }
        finally
        {
            Interlocked.Decrement(ref _pendingPhotos);
        }
    }

    private async Task<RecognizedMeterReading?> ReadInSlotAsync(
        Stream image, MeterFrame frame, CancellationToken cancellationToken)
    {
        await _slots.WaitAsync(cancellationToken);
        try
        {
            using var bitmap = DecodeFrame(image, frame);
            if (bitmap is null)
            {
                return null;
            }

            var reads = new List<(string Digits, float Score)>(Trims.Length);
            foreach (var (horizontal, vertical) in Trims)
            {
                cancellationToken.ThrowIfCancellationRequested();
                reads.Add(Read(bitmap, Trim(bitmap, horizontal, vertical)));
            }

            return Vote(reads);
        }
        finally
        {
            _slots.Release();
        }
    }

    public void Dispose()
    {
        _session?.Dispose();
        _slots.Dispose();
    }

    public static RecognizedMeterReading? Vote(IReadOnlyCollection<(string Digits, float Score)> reads)
    {
        var winner = reads
            .GroupBy(r => r.Digits)
            .OrderByDescending(g => g.Count())
            .ThenByDescending(g => g.Average(r => r.Score))
            .First();

        if (winner.Key.Length is < MinDigits or > MaxDigits || winner.Count() < MinAgreeingReads)
        {
            return null;
        }

        return new RecognizedMeterReading(
            decimal.Parse(winner.Key, CultureInfo.InvariantCulture),
            winner.Count() >= MinReliableReads && winner.Average(r => r.Score) >= MinReliableScore);
    }

    private InferenceSession GetSession()
    {
        lock (_sessionLock)
        {
            return _session ??= CreateSession(modelPath);
        }
    }

    private static InferenceSession CreateSession(string modelPath)
    {
        using var options = new SessionOptions { IntraOpNumThreads = 1, InterOpNumThreads = 1, EnableCpuMemArena = false };
        return new InferenceSession(modelPath, options);
    }

    private static SKBitmap? DecodeFrame(Stream image, MeterFrame frame)
    {
        using var data = SKData.Create(image);
        using var codec = data is null ? null : SKCodec.Create(data);
        if (codec is null || !AllowedFormats.Contains(codec.EncodedFormat))
        {
            return null;
        }

        if ((long)codec.Info.Width * codec.Info.Height > MaxPixels)
        {
            return null;
        }

        var (width, height) = codec.EncodedOrigin is SKEncodedOrigin.RightTop or SKEncodedOrigin.LeftBottom
            ? (codec.Info.Height, codec.Info.Width)
            : (codec.Info.Width, codec.Info.Height);
        var area = SKRect.Create(frame.X, frame.Y, frame.Width, frame.Height);
        area.Intersect(new SKRect(0, 0, width, height));
        if (area.Width < 1 || area.Height < 1 || area.Width / area.Height is < MinAspectRatio or > MaxAspectRatio)
        {
            return null;
        }

        using var photo = SKBitmap.Decode(codec);
        if (photo is null)
        {
            return null;
        }

        var cropped = new SKBitmap(new SKImageInfo((int)area.Width, (int)area.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(cropped);
        canvas.Translate(-area.Left, -area.Top);
        ApplyOrigin(canvas, codec.EncodedOrigin, width, height);
        canvas.DrawBitmap(photo, 0, 0);
        return cropped;
    }

    // Skia decodes the pixels as stored. Phones only rotate; mirrored photos are read as they are
    private static void ApplyOrigin(SKCanvas canvas, SKEncodedOrigin origin, int width, int height)
    {
        switch (origin)
        {
            case SKEncodedOrigin.RightTop:
                canvas.Translate(width, 0);
                canvas.RotateDegrees(90);
                break;
            case SKEncodedOrigin.BottomRight:
                canvas.Translate(width, height);
                canvas.RotateDegrees(180);
                break;
            case SKEncodedOrigin.LeftBottom:
                canvas.Translate(0, height);
                canvas.RotateDegrees(270);
                break;
        }
    }

    private static SKRect Trim(SKBitmap bitmap, float horizontal, float vertical) => new(
        bitmap.Width * horizontal,
        bitmap.Height * vertical,
        bitmap.Width * (1 - horizontal),
        bitmap.Height * (1 - vertical));

    private (string Digits, float Score) Read(SKBitmap bitmap, SKRect area)
    {
        var session = GetSession();
        using var results = session.Run([NamedOnnxValue.CreateFromTensor(session.InputNames[0], ToInput(bitmap, area))]);
        var scores = results[0].AsTensor<float>();

        var digits = new StringBuilder();
        var lowestScore = 1f;
        var previousClass = BlankClass;
        for (var step = 0; step < scores.Dimensions[1]; step++)
        {
            var (bestClass, bestScore) = (BlankClass, scores[0, step, BlankClass]);
            for (var digitClass = ZeroDigitClass; digitClass < ZeroDigitClass + 10; digitClass++)
            {
                if (scores[0, step, digitClass] > bestScore)
                {
                    (bestClass, bestScore) = (digitClass, scores[0, step, digitClass]);
                }
            }

            if (bestClass != BlankClass && bestClass != previousClass)
            {
                digits.Append((char)('0' + bestClass - ZeroDigitClass));
                lowestScore = Math.Min(lowestScore, bestScore);
            }

            previousClass = bestClass;
        }

        return (digits.ToString(), lowestScore);
    }

    private static DenseTensor<float> ToInput(SKBitmap bitmap, SKRect area)
    {
        var width = (int)MathF.Ceiling(InputHeight * area.Width / area.Height);
        using var scaled = new SKBitmap(new SKImageInfo(width, InputHeight, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(scaled))
        using (var source = SKImage.FromBitmap(bitmap))
        {
            canvas.DrawImage(
                source, area, new SKRect(0, 0, width, InputHeight), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        }

        var input = new DenseTensor<float>([1, 3, InputHeight, Math.Max(MinInputWidth, width)]);
        var pixels = scaled.GetPixelSpan();
        for (var y = 0; y < InputHeight; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var offset = y * scaled.RowBytes + x * scaled.BytesPerPixel;
                for (var channel = 0; channel < 3; channel++)
                {
                    input[0, channel, y, x] = pixels[offset + channel] / 127.5f - 1;
                }
            }
        }

        return input;
    }
}
