using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace ComplaintManagement.Application.Security;

/// <summary>
/// The server-side key for short codes and refresh tokens. Earlier keys stay usable for checking, so the key
/// can be rotated without voiding what people already hold.
/// </summary>
public sealed class SecretHashOptions
{
    public byte[] Key { get; set; } = [];
    public List<byte[]> PreviousKeys { get; } = [];
}

/// <summary>
/// HMAC-SHA-256. A plain hash would not do for a six-digit code: with only a million values it could be
/// reversed at once from a copy of the database.
/// </summary>
public sealed class SecretHasher(IOptions<SecretHashOptions> options)
{
    public string Hash(string value) => Hash(options.Value.Key, value);

    /// <summary>The value's hash under the current key and under each earlier key.</summary>
    public string[] Candidates(string value) =>
        [Hash(value), .. options.Value.PreviousKeys.Select(key => Hash(key, value))];

    public bool Matches(string value, string storedHash)
    {
        var stored = Encoding.ASCII.GetBytes(storedHash);
        var matched = false;
        foreach (var candidate in Candidates(value))
            matched |= CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(candidate), stored);
        return matched;
    }

    private static string Hash(byte[] key, string value) =>
        Convert.ToHexString(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(value)));
}
