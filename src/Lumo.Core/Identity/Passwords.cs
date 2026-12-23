using System.Security.Cryptography;
using Lumo.Core.Common;

namespace Lumo.Core.Identity;

public static class Passwords
{
    private static readonly string Dummy = Hash("zamanlama-esitleme");

    public static string Hash(string password) => BCrypt.Net.BCrypt.EnhancedHashPassword(password, 11);

    /// <summary>Kullanıcı yoksa da aynı süre harcanır; e-posta varlığı yanıt süresinden anlaşılmaz.</summary>
    public static bool Verify(string password, string? hash)
    {
        var ok = BCrypt.Net.BCrypt.EnhancedVerify(password, hash ?? Dummy);
        return ok && hash is not null;
    }

    public static void Check(Validator v, string field, string? password)
    {
        var p = password ?? "";
        v.Check(p.Length is >= 8 and <= 200 && p.Any(char.IsUpper) && p.Any(char.IsLower) && p.Any(char.IsDigit),
            field, "En az 8 karakter olmalı; büyük harf, küçük harf ve rakam içermelidir.");
    }

    public static string Generate()
    {
        // Karışan karakterler (0/O, 1/l/I) yok; telefonda okunabilir.
        const string upper = "ABCDEFGHJKMNPQRSTUVWXYZ", lower = "abcdefghjkmnpqrstuvwxyz", digit = "23456789";
        var chars = $"{RandomNumberGenerator.GetString(upper, 3)}{RandomNumberGenerator.GetString(lower, 6)}{RandomNumberGenerator.GetString(digit, 3)}".ToCharArray();
        RandomNumberGenerator.Shuffle<char>(chars);
        return new string(chars);
    }

    public static (string Token, byte[] Hash) NewToken()
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        return (token, HashToken(token));
    }

    public static byte[] HashToken(string token) => SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(token));
}
