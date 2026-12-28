using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace BoardingHouse.Application.Services.EmailVerification;

public static class VerificationTokens
{
    public const int Length = 43;

    public static (string Token, string Hash) Generate()
    {
        var token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        return (token, Hash(token));
    }

    public static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
