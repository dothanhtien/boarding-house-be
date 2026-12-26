using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.DTOs.UtilityReadings;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services.MeterReadings;
using BoardingHouse.Application.Services.Storage;
using BoardingHouse.Application.Services.Throttling;

namespace BoardingHouse.Application.Services;

public class MeterReadingRecognitionService(
    IRoomRepository roomRepository,
    IUtilityServiceRepository utilityServiceRepository,
    IUtilityReadingRepository utilityReadingRepository,
    IOrganizationScopeAccessor organizationScopeAccessor,
    ICurrentUserAccessor currentUserAccessor,
    IAttemptLimiter attemptLimiter,
    IMeterReadingRecognizer recognizer,
    ILogger<MeterReadingRecognitionService> logger) : IMeterReadingRecognitionService
{
    public const int RecognitionLimit = 30;
    public static readonly TimeSpan RecognitionWindow = TimeSpan.FromMinutes(1);

    public async Task<RecognizeUtilityReadingResponse> RecognizeAsync(
        Guid roomId, Guid serviceId, IFileUpload image, MeterFrame frame, CancellationToken cancellationToken = default)
    {
        var (_, organizationId) = await roomRepository.GetByIdWithOrganizationIdAsync(roomId, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.Room(roomId));

        await organizationScopeAccessor.EnsureScopeAsync(
            organizationId,
            PermissionResources.UtilityReading,
            PermissionActions.Create,
            NotFoundMessages.Room(roomId),
            cancellationToken);

        var meterServices = await utilityServiceRepository.ListMeterServicesOfRoomAsync(roomId, cancellationToken);
        if (meterServices.All(s => s.Id != serviceId))
        {
            const string message = "The room has no metered utility service with this id";
            throw new AppValidationException(message, new Dictionary<string, string[]> { ["serviceId"] = [message] });
        }

        var userId = currentUserAccessor.RequiredUser.Id;
        var attempt = await attemptLimiter.TryAcquireAsync(
            $"meter-reading:recognize:{userId}", RecognitionLimit, RecognitionWindow, cancellationToken);
        if (!attempt.Allowed)
        {
            logger.LogWarning("Meter reading recognition rejected: limit reached ({UserId})", userId);
            throw new AppTooManyRequestsException("Too many meter photos, please try again later", attempt.RetryAfter);
        }

        var latestReadings = await utilityReadingRepository.ListLatestByRoomIdAsync(roomId, cancellationToken);
        var previousValue = latestReadings.FirstOrDefault(r => r.ServiceId == serviceId)?.CurrentValue;

        await using var content = image.OpenReadStream();
        var recognized = await recognizer.RecognizeAsync(content, frame, cancellationToken);
        var suggestion = MeterReadingSuggestion.Of(recognized, previousValue);

        logger.LogInformation(
            "Meter photo read ({RoomId}, {ServiceId}, {SuggestedValue}, {Confidence}, {Issue})",
            roomId, serviceId, suggestion.Value, suggestion.Confidence, suggestion.Issue);

        return new RecognizeUtilityReadingResponse
        {
            ServiceId = serviceId,
            SuggestedValue = suggestion.Value,
            Confidence = suggestion.Confidence,
            Issue = suggestion.Issue,
            PreviousValue = previousValue
        };
    }
}
