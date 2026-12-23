using System.Security.Cryptography;
using System.Text;

namespace Lumo.Core.Common;

/// <summary>Veritabanında saklanması gereken gizli değerleri (ör. bayi SMTP şifresi) AES-256-GCM ile şifreler.</summary>
public sealed class SecretBox
{
    private readonly byte[] _key;

    public SecretBox(string appSecret)
    {
        if (string.IsNullOrWhiteSpace(appSecret) || appSecret.Length < 32)
            throw new InvalidOperationException("APP_SECRET tanımlı olmalı ve en az 32 karakter olmalıdır.");
        _key = HKDF.DeriveKey(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(appSecret), 32, info: "lumo-secretbox-v1"u8.ToArray());
    }

    public string Encrypt(string plain)
    {
        var data = Encoding.UTF8.GetBytes(plain);
        var result = new byte[12 + 16 + data.Length];
        RandomNumberGenerator.Fill(result.AsSpan(0, 12));
        using var aes = new AesGcm(_key, 16);
        aes.Encrypt(result.AsSpan(0, 12), data, result.AsSpan(28), result.AsSpan(12, 16));
        return Convert.ToBase64String(result);
    }

    public string Decrypt(string cipher)
    {
        var raw = Convert.FromBase64String(cipher);
        var plain = new byte[raw.Length - 28];
        using var aes = new AesGcm(_key, 16);
        aes.Decrypt(raw.AsSpan(0, 12), raw.AsSpan(28), raw.AsSpan(12, 16), plain);
        return Encoding.UTF8.GetString(plain);
    }
}
