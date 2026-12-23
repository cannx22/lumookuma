using Lumo.Core.Data;
using Lumo.Core.Metering;
using Microsoft.EntityFrameworkCore;

namespace Lumo.Core.Properties;

/// <summary>
/// Bina, daire ve sayaç silmenin tek yolu. Kayıt görünümden ve okuma sisteminden tamamen çıkar;
/// okuma geçmişi ve faturalar kendi satırlarında kalır. Çağıran işlem açar ve SaveChanges yapar.
/// </summary>
public sealed class RecordCloser(AppDb db, ReadingQueue queue)
{
    public async Task CloseBuildingsAsync(IReadOnlyList<Building> buildings, CancellationToken ct)
    {
        var ids = buildings.Select(x => x.Id).ToList();
        // Modem önce bırakılır: sayaç satırlarını da güncellediği için sayaçlar yüklenmeden yapılmalıdır.
        foreach (var modem in await db.Modems.Where(x => ids.Contains(x.BuildingId!.Value)).ToListAsync(ct))
        {
            await queue.ReleaseModemAsync(modem, ct);
            modem.BuildingId = null;
        }
        await CloseFlatsAsync(await db.Flats.Where(x => ids.Contains(x.BuildingId)).ToListAsync(ct), ct);
        foreach (var b in buildings) b.DeletedAt = DateTime.UtcNow;
    }

    public async Task CloseFlatsAsync(IReadOnlyList<Flat> flats, CancellationToken ct)
    {
        var ids = flats.Select(x => x.Id).ToList();
        await CloseMetersAsync(await db.Meters.Where(x => ids.Contains(x.FlatId)).ToListAsync(ct), ct);
        foreach (var f in flats) f.DeletedAt = DateTime.UtcNow;
    }

    public async Task CloseMetersAsync(IReadOnlyList<Meter> meters, CancellationToken ct)
    {
        await queue.CancelMetersAsync(meters.Select(x => x.Id).ToList(), ct);
        foreach (var m in meters) m.DeletedAt = DateTime.UtcNow;
    }
}
