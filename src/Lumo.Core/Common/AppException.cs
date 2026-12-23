namespace Lumo.Core.Common;

/// <summary>Kullanıcıya gösterilebilen iş kuralı hatası. Api katmanı bunu ProblemDetails'e çevirir.</summary>
public class AppException(int status, string code, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    public Dictionary<string, string>? Fields { get; init; }

    public static AppException NotFound(string what = "Kayıt") => new(404, "not_found", $"{what} bulunamadı.");
    public static AppException Forbidden() => new(403, "forbidden", "Bu işlem için yetkiniz yok.");
    public static AppException Conflict(string code, string message) => new(409, code, message);
    public static AppException Rule(string code, string message) => new(422, code, message);
}

/// <summary>Alan bazlı doğrulama. Tüm hatalar toplanır, tek seferde döner.</summary>
public sealed class Validator
{
    private readonly Dictionary<string, string> _errors = [];

    public string Required(string field, string? value, int max, int min = 1)
    {
        var v = value?.Trim() ?? "";
        if (v.Length == 0) _errors.TryAdd(field, "Bu alan zorunludur.");
        else if (v.Length < min) _errors.TryAdd(field, $"En az {min} karakter olmalıdır.");
        else if (v.Length > max) _errors.TryAdd(field, $"En fazla {max} karakter olabilir.");
        return v;
    }

    public string? Optional(string field, string? value, int max)
    {
        var v = value?.Trim();
        if (string.IsNullOrEmpty(v)) return null;
        if (v.Length > max) _errors.TryAdd(field, $"En fazla {max} karakter olabilir.");
        return v;
    }

    public string Email(string field, string? value)
    {
        var v = Required(field, value, 200).ToLowerInvariant();
        if (v.Length > 0 && (!System.Net.Mail.MailAddress.TryCreate(v, out var a) || a.Address != v || !a.Host.Contains('.')))
            _errors.TryAdd(field, "Geçerli bir e-posta adresi girin.");
        return v;
    }

    public void Check(bool ok, string field, string message)
    {
        if (!ok) _errors.TryAdd(field, message);
    }

    public void ThrowIfInvalid()
    {
        if (_errors.Count > 0)
            throw new AppException(400, "validation", "Lütfen işaretli alanları kontrol edin.") { Fields = _errors };
    }
}
