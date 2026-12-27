using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.SignalR;

namespace BoardingHouse.Api.Realtime;

// SignalR looks for ClaimTypes.NameIdentifier, but the JWT keeps its "sub" (MapInboundClaims = false)
public sealed class SubjectUserIdProvider : IUserIdProvider
{
    public string? GetUserId(HubConnectionContext connection) =>
        connection.User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
}
