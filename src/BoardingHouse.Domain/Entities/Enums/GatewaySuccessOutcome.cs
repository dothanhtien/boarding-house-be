namespace BoardingHouse.Domain.Entities.Enums;

public enum GatewaySuccessOutcome
{
    Apply,
    AlreadyApplied,
    ConfirmedByAnotherTransaction,
    PaidAfterVoid
}
