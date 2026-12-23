using System.Collections.Frozen;
using System.Text.Json;

namespace Lumo.Core.Locations;

public sealed record District(int Id, string Name);
public sealed record City(int Id, string Name, IReadOnlyList<District> Districts);

/// <summary>81 il ve 973 ilçe. Değişmeyen başvuru verisi olduğu için uygulamaya gömülüdür.</summary>
public static class Turkiye
{
    public static readonly IReadOnlyList<City> Cities = Load();
    private static readonly FrozenDictionary<int, City> ById = Cities.ToFrozenDictionary(x => x.Id);

    public static City? Find(int id) => ById.GetValueOrDefault(id);
    public static bool IsValid(int cityId, int? districtId) =>
        Find(cityId) is { } c && (districtId is null || c.Districts.Any(d => d.Id == districtId));

    private static IReadOnlyList<City> Load()
    {
        using var s = typeof(Turkiye).Assembly.GetManifestResourceStream("Lumo.Core.Locations.turkiye.json")!;
        return JsonSerializer.Deserialize<List<City>>(s, JsonSerializerOptions.Web)!;
    }
}
