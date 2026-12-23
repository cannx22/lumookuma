using System.Globalization;
using Lumo.Billing;
using ModemSimulatoru;

// Kullanım: dotnet run --project tools/ModemSimulatoru -- <sunucu> <port> <IMEI | yeni> [numara:tip:endeks ...]
// Tipler: kalorimetre, sicaksu, soguksu, elektrik, isipay. Örnek: 127.0.0.1 1071 yeni 12345678:kalorimetre:1520.5
if (args.Length < 3) { Console.WriteLine("Kullanım: <sunucu> <port> <IMEI | yeni> [numara:tip:endeks ...]"); return 1; }
var imei = args[2] == "yeni" ? SimulatedModem.MakeImei(Random.Shared.NextInt64()) : args[2];
Console.WriteLine($"IMEI: {imei}");
await using var modem = new SimulatedModem(imei) { Log = s => Console.WriteLine($"{DateTime.Now:HH:mm:ss} {s}"), Delay = TimeSpan.FromSeconds(1) };
foreach (var p in args[3..].Select(a => a.Split(':')))
    modem.With(new SimulatedMeter
    {
        Number = p[0], Index = double.Parse(p[2], CultureInfo.InvariantCulture),
        Type = p[1] switch { "kalorimetre" => MeterType.Calorimeter, "sicaksu" => MeterType.HotWater, "soguksu" => MeterType.ColdWater, "elektrik" => MeterType.Electric, "isipay" => MeterType.HeatShare, _ => throw new ArgumentException($"Bilinmeyen tip: {p[1]}") }
    });
while (true)
{
    try
    {
        await modem.ConnectAsync(args[0], int.Parse(args[1]));
        Console.WriteLine("Bağlandı");
        await modem.Closed;
        Console.WriteLine("Bağlantı kapandı");
    }
    catch (System.Net.Sockets.SocketException ex) { Console.WriteLine($"Bağlanılamadı: {ex.Message}"); }
    await Task.Delay(5000);
}
