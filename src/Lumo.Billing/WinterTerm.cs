namespace Lumo.Billing;

/// <summary>
/// Kış dönemi: gaz faturasından önce su ısıtma payı ayrılır; kalanın bir kısmı alana göre (ortak), gerisi kalorimetreye göre dağıtılır.
/// Az tüketen daire, bina ortalamasının belirli bir yüzdesinden az ödemez.
/// </summary>
internal static class WinterTerm
{
    /// <summary>m² başına bundan fazla tüketim ölçüm hatası sayılır ve ortalamaya katılmaz (yine de faturalanır).</summary>
    private const double MaxPlausibleUsagePerM2 = 30;

    private readonly record struct BuildingUsage(double Average, double? Lowest, double Highest);

    public static BillingResult Calculate(BillingInput input)
    {
        var p = input.Parameters;
        var buildingRate = p.ManipulationRate / 100d;
        var state = new TermState(input);
        state.CheckReadings();

        var calorimeters = state.Of(MeterType.Calorimeter);
        if (calorimeters.Count == 0) throw new BillingException("no_calorimeters", "Kış dönemi için binada kalorimetre olmalıdır. Yalnızca sıcak su varsa yaz dönemi seçin.");
        var undecided = calorimeters.Where(x => !x.Meter.IsValid && x.Meter.Sharing == SharingType.None).Select(x => x.Meter.Id).ToList();
        if (undecided.Count > 0) throw new BillingException("sharing_type_required", "Okunamayan kalorimetreler için paylaşım tipi seçin.", undecided);

        var hotMeters = state.Of(MeterType.HotWater);
        var hotAveragePerM2 = hotMeters.AverageUsagePerM2();
        var totalHotWater = 0d;
        foreach (var (flat, meter) in hotMeters)
        {
            if (!meter.IsValid) flat.Note(NoteCode.HotWaterDefective);
            var usage = meter.UsageOr(hotAveragePerM2 * flat.Input.FloorArea);
            flat.HotWaterUsage += usage;
            totalHotWater += usage;
        }
        foreach (var (flat, meter) in state.Of(MeterType.ColdWater))
        {
            if (!meter.IsValid) flat.Note(NoteCode.ColdWaterDefective);
            flat.ColdWaterUsage += meter.UsageOr(0);
        }

        var building = Measure(calorimeters);
        var invoicedGas = 0d;
        var estimatedGas = 0d;
        foreach (var (flat, meter) in calorimeters)
        {
            var average = building.Average * flat.Input.FloorArea;
            var (billed, note) = BilledUsage(meter, flat.Input.FloorArea, building, Rate(meter, buildingRate));
            estimatedGas += meter.UsageOr(average);
            invoicedGas += billed;

            var usage = meter.UsageOr(0);
            flat.GasUsage += usage;
            flat.GasAdjustment += meter.Sharing == SharingType.None && note is null ? 0 : billed - usage;
            if (note is { } n) flat.Note(n);
        }

        var waterHeatingGas = BillingEngine.WaterHeatingGas(p, (decimal)totalHotWater);
        estimatedGas += waterHeatingGas;
        var gasPrice = BillingEngine.GasUnitPrice(input, estimatedGas);
        var waterHeatingCost = (decimal)waterHeatingGas * gasPrice;
        var waterHeatingPerM3 = waterHeatingCost > 0 ? waterHeatingCost / (decimal)totalHotWater : 0m;
        if ((decimal)invoicedGas == 0m) throw new BillingException("no_heating_usage", "Kalorimetrelerde faturalanacak tüketim yok. Okumaları kontrol edin veya yaz dönemi seçin.");

        var sharedGasCost = (p.GasInvoiceAmount - waterHeatingCost) * (decimal)(p.SharedRate / 100f);
        var sharedPerM2 = BillingEngine.PerArea(sharedGasCost, calorimeters.SharedFloorArea());
        var heatingCost = p.GasInvoiceAmount - (sharedGasCost + waterHeatingCost);
        var unitPrice = heatingCost / (decimal)invoicedGas;

        var summary = new BillingSummary
        {
            WaterHeatingCost = waterHeatingCost, WaterHeatingCostPerM3 = waterHeatingPerM3, SharedGasCost = sharedGasCost, HeatingCost = heatingCost,
            HeatingCostPerM2 = BillingEngine.PerArea(heatingCost, calorimeters.FloorArea()), HeatingUnitPrice = unitPrice,
            HotWaterUsage = totalHotWater, HotWaterCityCost = (decimal)totalHotWater * p.WaterUnitPrice,
            AverageUsagePerM2 = building.Average, InvoicedGasUsage = invoicedGas, InvoicedFloorArea = calorimeters.FloorArea()
        };

        foreach (var flat in state.Flats)
        {
            var average = building.Average * flat.FloorArea;
            var ownRates = flat.Meters.Where(m => m is { IsValid: true, Type: MeterType.Calorimeter, ManipulationRate: not null }).Select(m => m.ManipulationRate!.Value).ToList();
            flat.MinimumGasUsage = average * (ownRates.Count > 0 ? ownRates.Average() / 100d : buildingRate);

            var gas = (decimal)flat.GasUsage * unitPrice;
            var adjustment = unitPrice * (decimal)flat.GasAdjustment;
            flat.HotWaterHeatingCost = (decimal)flat.HotWaterUsage * waterHeatingPerM3;
            flat.HotWaterCityCost = (decimal)flat.HotWaterUsage * p.WaterUnitPrice;
            flat.ColdWaterCost = (decimal)flat.ColdWaterUsage * p.WaterUnitPrice;
            decimal shared = 0m, discount = 0m, gasDiscount = 0m, adjustmentDiscount = 0m, sharedDiscount = 0m;

            if (flat.HasMeters && flat.Input.IsIncludedInShared)
            {
                shared = flat.Has(MeterType.Calorimeter) ? (decimal)flat.FloorArea * sharedPerM2 : 0m;
                flat.ApplyWaterExemptions(waterHeatingPerM3);
                var (any, full, limit) = flat.MainExemption(MeterType.Calorimeter);
                if (any && full) discount = Math.Max(shared + gas + adjustment, 0m);
                else if (any)
                {
                    // Düzeltme eksiyse indirim, dairenin gerçekten ödediği net ısınma bedelini aşamaz.
                    gasDiscount = SummerTerm.Take(gas + Math.Min(adjustment, 0m), ref limit);
                    adjustmentDiscount = SummerTerm.Take(adjustment, ref limit);
                    sharedDiscount = SummerTerm.Take(shared, ref limit);
                    discount = gasDiscount + adjustmentDiscount + sharedDiscount;
                }
            }

            flat.GasCost = gas - gasDiscount;
            flat.GasAdjustmentCost = adjustment - adjustmentDiscount;
            flat.SharedGasCost = shared - sharedDiscount;
            flat.Total += gas + adjustment + flat.HotWaterCityCost + flat.ColdWaterCost + shared + flat.HotWaterHeatingCost;
            flat.AddExtraCosts();
            flat.AddServiceFee();
            flat.Deduct(ExemptionKey.Calorimeter, discount);
            if (flat.HasMeters) AddEfficiencyNote(flat, average);
        }
        return state.Complete(summary, gasPrice);
    }

    private static double Rate(MeterInput meter, double buildingRate) => meter.ManipulationRate is { } own ? own / 100d : buildingRate;

    private static BuildingUsage Measure(List<FlatMeter> calorimeters)
    {
        double usageSum = 0, areaSum = 0, highest = 0;
        double? lowest = null;
        foreach (var (flat, meter) in calorimeters)
        {
            var area = flat.Input.FloorArea;
            var usage = meter.UsageOr(0);
            if (area == 0 || usage == 0) continue;
            var perM2 = usage / area;
            if (perM2 > MaxPlausibleUsagePerM2) continue;
            lowest = lowest is { } l ? Math.Min(l, perM2) : perM2;
            highest = Math.Max(highest, perM2);
            usageSum += usage;
            areaSum += area;
        }
        return new(areaSum > 0 ? usageSum / areaSum : 0, lowest, highest);
    }

    /// <summary>Sayacın faturalanacak tüketimi ve okunandan farklıysa nedeni.</summary>
    private static (double Usage, NoteCode? Note) BilledUsage(MeterInput meter, float area, BuildingUsage building, double rate)
    {
        var average = building.Average * area;
        switch (meter.Sharing)
        {
            case SharingType.BuildingAverage:
                return (average, NoteCode.BilledByBuildingAverage);
            case SharingType.BuildingHighest:
                return (building.Highest * area, NoteCode.BilledByBuildingHighest);
            case SharingType.BuildingLowest:
                if (rate > 0) return (average * rate, NoteCode.BilledByBuildingLowest);
                if (building.Lowest is not { } lowest) throw new BillingException("no_heating_usage", "Binada geçerli ısınma okuması olmadığı için en düşük değer bulunamıyor.", [meter.Id]);
                return (lowest * area, NoteCode.BilledByBuildingLowest);
            default:
                var usage = meter.UsageOr(0);
                return usage < average * rate ? (average * rate, NoteCode.BilledByMinimumHeating) : (usage, null);
        }
    }

    private static void AddEfficiencyNote(FlatState flat, double average)
    {
        if (flat.GasUsage < flat.MinimumGasUsage) flat.Note(NoteCode.CanIncreaseThermostat);
        else if (average > 0 && flat.GasUsage < average) flat.Note(NoteCode.EfficientHeating, 100d * (1d - flat.GasUsage / average));
        else if (average > 0 && flat.GasUsage > average) flat.Note(NoteCode.HighHeatingUsage, 100d * (flat.GasUsage / average));
    }
}
