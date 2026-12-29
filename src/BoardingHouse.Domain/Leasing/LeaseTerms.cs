namespace BoardingHouse.Domain.Leasing;

public sealed record LeaseTerms(
    Guid? PreviousLeaseId,
    string LeaseCode,
    DateOnly StartDate,
    DateOnly? EndDate,
    decimal MonthlyRent,
    decimal DepositAmount);
