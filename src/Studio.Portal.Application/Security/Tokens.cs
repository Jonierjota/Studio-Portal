using System.Security.Cryptography;
using System.Text;

namespace Studio.Portal.Application.Security;

/// <summary>Genera tokens aleatorios (256 bits) y su hash SHA-256 para guardarlos sin el valor original.</summary>
public static class Tokens
{
    public static string New(int bytes = 32) => Base64Url(RandomNumberGenerator.GetBytes(bytes));

    public static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public static bool FixedTimeEquals(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

    public static string Base64Url(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Código de recuperación legible: 10 caracteres sin ambigüedades, agrupados.</summary>
    public static string NewRecoveryCode()
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var chars = new char[10];
        for (var i = 0; i < chars.Length; i++) chars[i] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
        return new string(chars, 0, 5) + "-" + new string(chars, 5, 5);
    }

    public static string NormalizeRecoveryCode(string code) => code.Trim().ToUpperInvariant().Replace(" ", "", StringComparison.Ordinal);
}
