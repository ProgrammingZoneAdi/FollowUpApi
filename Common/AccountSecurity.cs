using System.Security.Cryptography;
using System.Text;

namespace FollowUpApi.Common;

public static class AccountSecurity
{
    public static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    public static string Hash(string raw) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
    public static bool ValidToken(string? token) => token is { Length: 64 } && token.All(Uri.IsHexDigit);
    public static bool StrongPassword(string? password) => password is { Length: >= 8 and <= 128 }
        && password.Any(char.IsUpper) && password.Any(char.IsLower) && password.Any(char.IsDigit)
        && password.Any(character => !char.IsLetterOrDigit(character));
}
