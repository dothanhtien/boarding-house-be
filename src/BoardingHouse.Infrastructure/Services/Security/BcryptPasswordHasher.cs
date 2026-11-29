using BoardingHouse.Application.Services.Security;

namespace BoardingHouse.Infrastructure.Services.Security;

public class BcryptPasswordHasher(int workFactor = BcryptPasswordHasher.DefaultWorkFactor) : IPasswordHasher
{
    public const int DefaultWorkFactor = 12;

    public string Hash(string password) => BCrypt.Net.BCrypt.HashPassword(password, workFactor);

    public bool Verify(string password, string passwordHash) => BCrypt.Net.BCrypt.Verify(password, passwordHash);
}
