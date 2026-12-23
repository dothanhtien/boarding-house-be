using System.Text.Json.Serialization;
using BoardingHouse.Application.Common;

namespace BoardingHouse.Application.DTOs.Users;

// Email and phone stay with staff (PATCH /api/users/{id}): an unverified new email would lock a self-registered user out
public record UpdateMyProfileRequest
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Optional<string> FullName { get; init; }
}
