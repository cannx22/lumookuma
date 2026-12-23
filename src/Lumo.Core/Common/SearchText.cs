using System.Text;

namespace Lumo.Core.Common;

/// <summary>Aramada "Şişli", "sisli" ve "ŞİŞLİ" aynı sonucu verir; veritabanı diline bağlı değildir.</summary>
public interface ISearchable
{
    string SearchText { get; set; }
    IEnumerable<string?> SearchParts();
}

public static class SearchFold
{
    public static string Fold(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var sb = new StringBuilder(value.Length);
        foreach (var ch in value.Trim())
            sb.Append(ch switch
            {
                'I' or 'ı' or 'İ' => 'i', 'Ş' or 'ş' => 's', 'Ğ' or 'ğ' => 'g', 'Ü' or 'ü' => 'u',
                'Ö' or 'ö' => 'o', 'Ç' or 'ç' => 'c', 'Â' or 'â' => 'a', 'Î' or 'î' => 'i', 'Û' or 'û' => 'u',
                _ => char.ToLowerInvariant(ch)
            });
        return sb.ToString();
    }

    public static string Join(IEnumerable<string?> parts) => string.Join(' ', parts.Select(Fold).Where(x => x.Length > 0));
}

public sealed record Page<T>(IReadOnlyList<T> Items, int Total);

public sealed record PageQuery(int Page = 1, int PageSize = 25, string? Search = null)
{
    public int Skip => (Math.Clamp(Page, 1, 100_000) - 1) * Take;
    public int Take => Math.Clamp(PageSize, 1, 200);
    public string Term => SearchFold.Fold(Search);
}
