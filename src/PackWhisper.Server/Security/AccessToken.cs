using System.Security.Cryptography;
using System.Text;

namespace PackWhisper.Server.Security;

/// <summary>Per-launch random secret (section 2). 32 random bytes, URL-safe.</summary>
public sealed class AccessToken
{
    public AccessToken(string? value = null) =>
        Value = value ?? Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public string Value { get; }

    /// <summary>Constant-time comparison, so response timing reveals nothing about the token.</summary>
    public bool Matches(string? candidate) =>
        candidate is not null &&
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(candidate), Encoding.UTF8.GetBytes(Value));
}
