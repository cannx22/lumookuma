using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using Lumo.Billing;

// Kullanım: <orijinal|duzeltilmis> <adet> <eski docs klasörü> [altın dosya]
var patched = args[0] == "duzeltilmis";
var count = int.Parse(args[1]);
var now = DateTime.UtcNow;
var started = System.Diagnostics.Stopwatch.GetTimestamp();
long oldTicks = 0;
var tally = new ConcurrentDictionary<string, int>();
var failures = new ConcurrentBag<string>();
void Count(string key) => tally.AddOrUpdate(key, 1, (_, n) => n + 1);

Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 3) }, seed => Compare($"tohum {seed}", Scenarios.Random(seed, now)));

/// <returns>Yalnızca iki motor da sonuç verdi ve sonuçlar birebir aynıysa doğru.</returns>
bool Compare(string name, BillingInput input)
{
    BillingResult? old = null, fresh = null;
    Exception? oldError = null, freshError = null;
    var t = System.Diagnostics.Stopwatch.GetTimestamp();
    try { old = OldEngine.Calculate(input); } catch (Exception e) { oldError = e; }
    Interlocked.Add(ref oldTicks, System.Diagnostics.Stopwatch.GetTimestamp() - t);
    try { fresh = BillingEngine.Calculate(input); } catch (Exception e) { freshError = e; }
    if (freshError is not null and not BillingException) { failures.Add($"{name}: yeni motor beklenmedik hata {freshError}"); return false; }

    var ownRate = input.Flats.Any(f => f.Meters.Any(m => m.ManipulationRate is not null)) && input.Term == TermType.Winter;
    if (!patched && ownRate) { Count("atlandı: sayaca özel oran (onaylı düzeltme 1; düzeltilmiş kopyada sınanır)"); return false; }
    if (old is not null && fresh is not null)
    {
        var limited = input.Flats.Where(f => f.Meters.Any(m => m is { Type: MeterType.Calorimeter, IsExempt: true, ExemptAmount: > 0 })).Select(f => f.Id).ToHashSet();
        if (patched && fresh.Invoices.Any(i => i.GasAdjustment < 0 && limited.Contains(i.FlatId)))
        { Count("atlandı: eksi fark + tutarlı muafiyet (eski sistemde hiç hesaplanamıyordu)"); return false; }
        var diff = Diff(old, fresh);
        if (diff is null) Count($"BİREBİR AYNI: {input.Term}");
        else failures.Add($"{name} {input.Term}: {diff}");
        return diff is null;
    }
    var o = oldError?.GetType().Name + (oldError is ArgumentOutOfRangeException or DivideByZeroException or OverflowException ? "" : ":" + oldError?.Message.Split('\n')[0]);
    if (old is null && fresh is null) Count($"ikisi de reddetti: {o} -> {((BillingException)freshError!).Code}");
    else if (old is null)
    {
        // Yalnızca nedeni bilinen iki çökmede yeni motor sonuç verebilir.
        if (!patched && oldError is ArgumentOutOfRangeException && input.Flats.Any(f => f.Meters.Any(m => m.Sharing != SharingType.None))) Count("eski çöküyordu, yeni hesaplıyor: bina değerinden fazla tüketmiş sayaç (onaylı düzeltme 2)");
        else if (oldError is DivideByZeroException && !input.Flats.Any(f => f.IsIncludedInShared && f.FloorArea > 0 && f.Meters.Any(m => m.Type == (input.Term == TermType.Winter ? MeterType.Calorimeter : MeterType.HotWater))))
            Count("eski çöküyordu, yeni hesaplıyor: ortak gider 0 ve paylaşacak daire yok (onaylı düzeltme 7)");
        else if (oldError is DivideByZeroException && fresh!.UndistributedExemptions > 0) Count("eski çöküyordu, yeni hesaplıyor: muafiyeti üstlenecek alan yok (onaylı düzeltme 7)");
        else failures.Add($"{name}: eski reddetti ({o}) ama yeni hesapladı {string.Join(" < ", oldError!.StackTrace!.Split((char)10).Where(l => l.Contains("line")).Take(3).Select(l => l[^130..].Trim()))}");
    }
    else failures.Add($"{name}: eski hesapladı ama yeni reddetti: {freshError!.Message}");
    return false;
}

// Tolerans yok: decimal ve double değerler bit bit aynı olmalı.
static string? Diff(BillingResult a, BillingResult b)
{
    if (a.GasUnitPrice != b.GasUnitPrice) return $"birim fiyat {a.GasUnitPrice} / {b.GasUnitPrice}";
    if (a.Summary != b.Summary) return $"özet\n  eski {a.Summary}\n  yeni {b.Summary}";
    if (a.Invoices.Count != b.Invoices.Count) return $"fatura sayısı {a.Invoices.Count} / {b.Invoices.Count}";
    foreach (var (x, y) in a.Invoices.Zip(b.Invoices))
    {
        if (x with { Notes = [], ExtraCosts = [] } != y with { Notes = [], ExtraCosts = [] }) return $"fatura\n  eski {x}\n  yeni {y}";
        if (!x.ExtraCosts.SequenceEqual(y.ExtraCosts)) return "ek gider satırları";
        // Bina ortalaması 0 iken eskide "sonsuz %" notu çıkıyordu; o not yeni sistemde yazılmaz. Eski sistem kışın "sıcak su arızalı" notunu iki kez yazıyordu; tekrarlar sayılmaz.
        if (!x.Notes.Where(n => n.Rate is null || double.IsFinite(n.Rate.Value)).DistinctBy(n => n.Code).ToHashSet().SetEquals(y.Notes)) return $"notlar: {string.Join(",", x.Notes)} / {string.Join(",", y.Notes)}";
    }
    return null;
}

foreach (var file in Directory.GetFiles(args[2], "billingtern*.json").Order())
{
    var (input, recorded) = Scenarios.FromSample(file, now);
    var name = Path.GetFileName(file);
    Compare(name, input);
    try
    {
        var old = OldEngine.Calculate(input);
        var same = old.Invoices.Zip(recorded).Count(x => Math.Abs(x.First.Total - x.Second) <= 0.02m);
        Console.WriteLine($"örnek {name}: {input.Flats.Count} daire, dosyada kayıtlı tutarla aynı çıkan (eski kod): {same}, toplam {old.Invoices.Sum(x => x.Total):F2} / kayıtlı {recorded.Sum():F2}");
    }
    catch (Exception e) { Console.WriteLine($"örnek {name}: eski kod hesaplayamadı: {e.Message}"); }
}

if (args.Length > 3 && failures.IsEmpty)
{
    var json = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, IgnoreReadOnlyProperties = true };
    var golden = new List<Golden>();
    void Add(string name, BillingInput input)
    {
        if (Compare(name, input)) golden.Add(new Golden(name, input, OldEngine.Calculate(input)));
    }
    // Gerçek bina örnekleri bilerek yazılmaz: müşteri verisi, sayı olarak bile depoya girmez.
    for (var seed = 0; golden.Count < 150; seed++)
    {
        var input = Scenarios.Random(seed, now);
        if (input.Flats.Count <= 15) Add($"tohum-{seed}", input);
    }
    using var gz = new System.IO.Compression.GZipStream(File.Create(args[3]), System.IO.Compression.CompressionLevel.SmallestSize);
    JsonSerializer.Serialize(gz, golden, json);
    Console.WriteLine($"{golden.Count} altın senaryo yazıldı.");
}
foreach (var (k, v) in tally.OrderByDescending(x => x.Value)) Console.WriteLine($"{v,7}  {k}");
Console.WriteLine($"süre {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalSeconds:F0} sn (eski motor, tüm çekirdekler toplamı {System.Diagnostics.Stopwatch.GetElapsedTime(0, oldTicks).TotalSeconds:F0} sn)");
Console.WriteLine($"FARK: {failures.Count}");
foreach (var f in failures.Take(3)) Console.WriteLine(f);
return failures.IsEmpty ? 0 : 1;

record Golden(string Name, BillingInput Input, BillingResult Expected);
