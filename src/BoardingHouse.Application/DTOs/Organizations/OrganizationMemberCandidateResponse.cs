namespace BoardingHouse.Application.DTOs.Organizations;

public record OrganizationMemberCandidateResponse
{
    public required Guid Id { get; init; }
    public required string FullName { get; init; }
    public string? MaskedPhone { get; init; }
    public string? MaskedEmail { get; init; }
    public required bool IsActive { get; init; }
    public required bool IsMember { get; init; }
}
