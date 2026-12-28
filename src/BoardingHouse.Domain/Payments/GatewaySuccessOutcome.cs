namespace BoardingHouse.Domain.Payments;

public enum GatewaySuccessOutcome
{
    Apply,
    AlreadyApplied,
    ConfirmedByAnotherTransaction,
    PaidAfterVoid
}
