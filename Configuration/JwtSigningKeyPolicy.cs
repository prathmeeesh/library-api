using System.Security.Cryptography;
using System.Text;

namespace LibraryApi.Configuration;

/// <summary>
/// Rejects common configuration mistakes and this repository's exposed key.
/// These checks cannot establish entropy: operators must generate keys randomly.
/// </summary>
public static class JwtSigningKeyPolicy
{
    // SHA-256 fingerprint only; never restore the exposed value to source or tests.
    private const string ExposedKeySha256 =
        "3CE1F844400834DE1873EAF3EE66ECD992999F6D04541AE538603DEA8B7AFB8F";

    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public static bool IsAcceptable(string? key)
    {
        if (string.IsNullOrEmpty(key)
            || key.Any(character => char.IsWhiteSpace(character) || char.IsControl(character))
            || key.All(character => character == key[0]))
            return false;

        byte[] bytes;
        try
        {
            bytes = StrictUtf8.GetBytes(key);
        }
        catch (EncoderFallbackException)
        {
            return false;
        }

        try
        {
            if (bytes.Length < 32
                || Convert.ToHexString(SHA256.HashData(bytes)) == ExposedKeySha256)
                return false;

            // Recognise common example values without silently trimming/changing keys.
            var normalized = new string(key.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
            return !normalized.Contains("placeholder", StringComparison.Ordinal)
                && !normalized.StartsWith("changeme", StringComparison.Ordinal)
                && !normalized.StartsWith("replaceme", StringComparison.Ordinal)
                && !normalized.StartsWith("yourjwt", StringComparison.Ordinal)
                && !normalized.StartsWith("yoursecret", StringComparison.Ordinal)
                && !normalized.StartsWith("yoursigningkey", StringComparison.Ordinal)
                && !normalized.StartsWith("examplekey", StringComparison.Ordinal)
                && !(key.StartsWith('<') && key.EndsWith('>'))
                && !(key.StartsWith("${", StringComparison.Ordinal) && key.EndsWith('}'));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }
}
