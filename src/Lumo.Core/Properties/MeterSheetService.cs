using Lumo.Billing;
using Lumo.Core.Common;
using Lumo.Core.Data;
using Lumo.Core.Identity;
using Lumo.Core.Metering;
using Lumo.Core.Resellers;
using Microsoft.EntityFrameworkCore;

namespace Lumo.Core.Properties;

/// <summary>Excel'deki bir satır. Boş hücre null'dır ve kayıtlı değeri değiştirmez.</summary>
public sealed record SheetRow(int Row, string? Block, string? FlatNumber, string? OccupantName, string? Email, string? Phone, float? FloorArea, int? Floor, Room? Room, ReadingMethod? Method, MeterType? Type, string? MeterNumber,
    DateOnly? InstalledOn, DateTime? FirstReadingAt, DateTime? LastReadingAt, double? FirstIndex, double? LastIndex, IReadOnlyList<string> Errors);
public sealed record SheetMessage(int Row, string Text);
/// <param name="Applied">Hata varsa veya yalnızca ön izleme istendiyse false; hiçbir kayıt değişmemiştir.</param>
public sealed record SheetResult(bool Applied, int Rows, int NewFlats, int UpdatedFlats, int NewMeters, int UpdatedMeters, int IndexChanges, IReadOnlyList<SheetMessage> Errors, IReadOnlyList<SheetMessage> Warnings);
public sealed record SheetExportRow(string Block, bool IsDefective, FlatDto Flat, MeterDto? Meter);

/// <summary>Daire, sayaç ve endekslerin toplu aktarımı. Ya dosyanın tamamı işlenir ya hiçbiri.</summary>
public sealed class MeterSheetService(AppDb db, CurrentUser current, PackageService packages, FlatService flatService, ReadingQueue queue, TimeProvider clock)
{
    public const int MaxRows = 10_000;
    private const float DefaultArea = 100;

    public async Task<(string Name, IReadOnlyList<SheetExportRow> Rows)> ExportAsync(Guid? buildingId, Guid? siteId, CancellationToken ct)
    {
        var (name, buildings) = await TargetAsync(buildingId, siteId, ct);
        var rows = new List<SheetExportRow>();
        foreach (var b in buildings)
            foreach (var f in await flatService.ListAsync(b.Id, ct))
                if (f.Meters.Count == 0) rows.Add(new(b.Name, false, f, null));
                else rows.AddRange(f.Meters.Select(m => new SheetExportRow(b.Name, m.IsDefective, f, m)));
        return (name, rows);
    }

    public async Task<SheetResult> ImportAsync(Guid? buildingId, Guid? siteId, IReadOnlyList<SheetRow> rows, bool apply, CancellationToken ct)
    {
        var reseller = current.RequireReseller();
        if (rows.Count == 0) throw AppException.Rule("empty_sheet", "Dosyada aktarılacak satır yok.");
        if (rows.Count > MaxRows) throw AppException.Rule("too_many_rows", $"Tek dosyada en fazla {MaxRows} satır aktarılabilir.");
        var now = clock.GetUtcNow().UtcDateTime;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var (_, buildings) = await TargetAsync(buildingId, siteId, ct);
        var ids = buildings.Select(x => x.Id).ToList();
        // Sayaçları dairenin listesi üzerinden değil ayrı tutuyoruz: silinmişler süzgeçle zaten gelmez.
        var flats = (await db.Flats.Where(x => ids.Contains(x.BuildingId)).ToListAsync(ct)).ToDictionary(x => (x.BuildingId, x.SortKey));
        var meters = (await db.Meters.Where(x => ids.Contains(x.BuildingId)).ToListAsync(ct)).GroupBy(x => (x.BuildingId, Bare(x.Number))).ToDictionary(g => g.Key, g => g.First());
        var flatNumbers = flats.Values.ToDictionary(x => x.Id, x => x.Number);

        var (errors, warnings) = (new List<SheetMessage>(), new List<SheetMessage>());
        var seen = new Dictionary<(Guid, string), int>();
        var (newFlats, changedFlats, newMeters, changedMeters) = (new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>());
        var toManual = new List<Guid>();
        var indexChanges = 0;
        foreach (var r in rows)
        {
            var before = errors.Count;
            void Bad(string text) => errors.Add(new(r.Row, text));
            foreach (var e in r.Errors) Bad(e);
            var building = Block(buildings, r.Block);
            if (building is null) Bad(string.IsNullOrWhiteSpace(r.Block) ? "BLOK boş. Sitede hangi blok olduğu yazılmalıdır." : $"\"{r.Block}\" adında bir blok yok.");
            var number = r.FlatNumber?.Trim() ?? "";
            if (number.Length == 0) Bad("DAİRE NO boş.");
            else if (number.Length > 20) Bad("DAİRE NO en fazla 20 karakter olabilir.");
            if (r.FloorArea is <= 0 or > 100_000) Bad("ALAN sıfırdan büyük olmalıdır.");
            if (r.Floor is < -20 or > 200) Bad("KAT geçersiz.");
            if (r.OccupantName?.Length > 150) Bad("AD SOYAD en fazla 150 karakter olabilir.");
            if (r.Phone?.Length > 30) Bad("TELEFON en fazla 30 karakter olabilir.");
            if (r.Email is not null && !ValidEmail(r.Email)) Bad("E-POSTA geçersiz.");
            if (r.FirstIndex is < 0 or >= 1e12 || r.LastIndex is < 0 or >= 1e12) Bad("Endeks geçersiz.");
            if (r.FirstReadingAt > now || r.LastReadingAt > now) Bad("Okuma tarihi gelecekte olamaz.");

            var meterNo = Meter.NormalizeNumber(r.MeterNumber);
            var hasMeter = meterNo.Length > 0;
            if (!hasMeter && (r.FirstIndex ?? r.LastIndex) is not null) Bad("SAYAÇ NO boş ama endeks yazılmış.");
            if (meterNo.Length > 20) Bad("SAYAÇ NO en fazla 20 harf veya rakam olabilir.");
            Meter? meter = null;
            if (building is not null && hasMeter)
            {
                var key = (building.Id, Bare(meterNo));
                if (!seen.TryAdd(key, r.Row)) Bad($"SAYAÇ NO {meterNo} dosyada iki kez var (ilki {seen[key]}. satırda).");
                else meters.TryGetValue(key, out meter);
                if (meter is null && r.Type is null && r.Errors.Count == 0) Bad("Yeni sayaç için SAYAÇ TİPİ yazılmalıdır.");
                if (meter is null && r.Method is null && r.Errors.Count == 0) Bad("Yeni sayaç için PROTOKOL yazılmalıdır.");
                if ((r.Method ?? meter?.Method) == ReadingMethod.Modem && !MBusNumber.IsValid(meterNo)) Bad("Modemle okunan sayacın numarası en fazla 8 haneli ve yalnızca rakam olmalıdır.");
                if (meter is not null && flatNumbers.TryGetValue(meter.FlatId, out var owner) && Flat.MakeSortKey(owner) != Flat.MakeSortKey(number)) Bad($"SAYAÇ NO {meterNo}, {owner} numaralı dairede kayıtlı.");
                var (first, last) = (r.FirstIndex ?? meter?.FirstIndex, r.LastIndex ?? meter?.LastIndex);
                if ((r.FirstIndex ?? r.LastIndex) is not null && last < first) Bad($"SON ENDEKS ({last}) ilk endeksten ({first}) küçük.");
            }
            if (errors.Count > before || building is null) continue;

            // Daire
            if (!flats.TryGetValue((building.Id, Flat.MakeSortKey(number)), out var flat))
            {
                flat = new Flat { ResellerId = reseller, BuildingId = building.Id, Number = number, FloorArea = r.FloorArea ?? DefaultArea };
                if (r.FloorArea is null) warnings.Add(new(r.Row, $"Daire {number}: alan yazılmadığı için {DefaultArea} m² kabul edildi."));
                db.Add(flat);
                flats[(building.Id, Flat.MakeSortKey(number))] = flat;
                flatNumbers[flat.Id] = number;
                newFlats.Add(flat.Id);
            }
            var old = (flat.OccupantName, flat.Email, flat.Phone, flat.FloorArea, flat.Floor);
            (flat.OccupantName, flat.Email, flat.Phone) = (r.OccupantName?.Trim() ?? flat.OccupantName, r.Email?.Trim().ToLowerInvariant() ?? flat.Email, r.Phone?.Trim() ?? flat.Phone);
            (flat.FloorArea, flat.Floor) = (r.FloorArea ?? flat.FloorArea, r.Floor ?? flat.Floor);
            if (old != (flat.OccupantName, flat.Email, flat.Phone, flat.FloorArea, flat.Floor) && !newFlats.Contains(flat.Id)) changedFlats.Add(flat.Id);
            if (!hasMeter) continue;

            // Sayaç
            if (meter is null)
            {
                meter = new Meter { ResellerId = reseller, BuildingId = building.Id, FlatId = flat.Id, Number = meterNo, Type = r.Type!.Value, Method = r.Method!.Value, Room = r.Room, InstalledOn = r.InstalledOn };
                db.Add(meter);
                newMeters.Add(meter.Id);
                if ((r.LastIndex ?? r.FirstIndex) is { } index)
                {
                    meter.FirstIndex = r.FirstIndex ?? index;
                    var at = r.LastReadingAt ?? now;
                    meter.FirstReadingAt = meter.TermFirstReadingAt = r.FirstReadingAt < at ? r.FirstReadingAt : at;
                    meter.Record(index, at);
                    AddReading(meter, index, at);
                    indexChanges++;
                }
                continue;
            }
            var was = (meter.Type, meter.Method, meter.Room, meter.InstalledOn);
            if (r.Type is { } type && type != meter.Type && type != MeterType.Calorimeter) (meter.Sharing, meter.ManipulationRate, meter.SharingIsPersistent) = (SharingType.None, null, false);
            (meter.Type, meter.Method, meter.Room, meter.InstalledOn) = (r.Type ?? meter.Type, r.Method ?? meter.Method, r.Room ?? meter.Room, r.InstalledOn ?? meter.InstalledOn);
            if (was != (meter.Type, meter.Method, meter.Room, meter.InstalledOn)) changedMeters.Add(meter.Id);
            if (was.Method == ReadingMethod.Modem && meter.Method == ReadingMethod.Manual) toManual.Add(meter.Id);
            var firstChanged = r.FirstIndex is { } f && f != meter.FirstIndex;
            var lastChanged = r.LastIndex is { } l && l != meter.LastIndex;
            if (!firstChanged && !lastChanged) continue;
            // Eski bir dosya, sonradan modemden gelen okumayı ezemez.
            if (r.LastReadingAt is { } given && meter.TermLastReadingAt is { } newest && given < newest.AddMinutes(-1))
            {
                warnings.Add(new(r.Row, $"SAYAÇ NO {meter.Number}: sistemde daha yeni bir okuma var, endeks değiştirilmedi."));
                continue;
            }
            if (firstChanged)
            {
                db.Audit("meter.first-index", meter.Id, $"{meter.Number}: {meter.FirstIndex} -> {r.FirstIndex} (Excel)");
                meter.FirstIndex = r.FirstIndex;
            }
            if (lastChanged)
            {
                // Tarih değiştirilmeden yalnızca endeks düzeltildiyse okuma şimdi yapılmış sayılır.
                var at = r.LastReadingAt is { } d && !(d < meter.TermLastReadingAt?.AddMinutes(1)) ? d : now;
                meter.Record(r.LastIndex!.Value, at);
                AddReading(meter, r.LastIndex.Value, at);
            }
            changedMeters.Add(meter.Id);
            indexChanges++;
        }

        if (errors.Count == 0)
        {
            try { await packages.RequireRoomAsync(reseller, 0, newMeters.Count, ct); }
            catch (AppException ex) when (ex.Code == "meter_limit") { errors.Add(new(0, ex.Message)); }
        }
        var ok = errors.Count == 0 && apply;
        if (ok)
        {
            await queue.CancelMetersAsync(toManual, ct);
            db.Audit("meters.import", buildingId ?? siteId, $"{newFlats.Count} daire, {newMeters.Count} sayaç eklendi; {changedMeters.Count} sayaç güncellendi");
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        return new(ok, rows.Count, newFlats.Count, changedFlats.Count, newMeters.Count, changedMeters.Count, indexChanges, errors, warnings);
    }

    private void AddReading(Meter m, double index, DateTime at) =>
        db.Add(new Reading { ResellerId = m.ResellerId, MeterId = m.Id, MeterNumber = m.Number, At = at, Source = ReadingSource.Excel, Index = index, UserId = current.UserId });

    private async Task<(string Name, List<Building> Buildings)> TargetAsync(Guid? buildingId, Guid? siteId, CancellationToken ct)
    {
        if (buildingId is { } id)
        {
            var b = await db.Buildings.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound("Bina");
            return (b.Name, [b]);
        }
        var site = await db.Sites.FirstOrDefaultAsync(x => x.Id == siteId, ct) ?? throw AppException.NotFound("Site");
        return (site.Name, await db.Buildings.Where(x => x.SiteId == site.Id).OrderBy(x => x.Name).ToListAsync(ct));
    }

    /// <summary>"A" ile "A Blok" aynı sayılır. Tek binada BLOK boş bırakılabilir.</summary>
    private static Building? Block(List<Building> buildings, string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return buildings.Count == 1 ? buildings[0] : null;
        return buildings.FirstOrDefault(b => Key(b.Name) == Key(name));
        static string Key(string s) => string.Join(' ', SearchFold.Fold(s).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(x => x is not ("blok" or "blogu" or "block")));
    }

    private static string Bare(string number) => number.TrimStart('0');
    private static bool ValidEmail(string v) => v.Length <= 200 && System.Net.Mail.MailAddress.TryCreate(v.Trim(), out var a) && a.Address == v.Trim() && a.Host.Contains('.');
}
