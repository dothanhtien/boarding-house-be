using BoardingHouse.Application.DTOs.UtilityReadings;
using BoardingHouse.Application.Services.MeterReadings;
using BoardingHouse.Application.Services.Storage;

namespace BoardingHouse.Application.Services;

public interface IMeterReadingRecognitionService
{
    Task<RecognizeUtilityReadingResponse> RecognizeAsync(
        Guid roomId, Guid serviceId, IFileUpload image, MeterFrame frame, CancellationToken cancellationToken = default);
}
