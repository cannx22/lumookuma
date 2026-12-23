namespace Lumo.Billing;

/// <summary>
/// Yaz dönemi: gaz yalnızca suyu ısıtır. Faturanın hesaplanan su ısıtma maliyetini aşan kısmı (kayıp) alana göre paylaşılır.
/// </summary>
internal static class SummerTerm
{
    public static BillingResult Calculate(BillingInput input)
    {
        var p = input.Parameters;
        var state = new TermState(input);
        state.CheckReadings();
        var hotMeters = state.Of(MeterType.HotWater);
        if (hotMeters.Count == 0) throw new BillingException("no_hot_water_meters", "Yaz dönemi için binada sıcak su sayacı olmalıdır.");

        var averagePerM2 = hotMeters.AverageUsagePerM2();
        var totalHotWater = 0d;
        foreach (var (flat, meter) in hotMeters)
        {
            if (!meter.IsValid) flat.Note(NoteCode.HotWaterDefective);
            var usage = meter.UsageOr(averagePerM2 * flat.Input.FloorArea);
            flat.HotWaterUsage += usage;
            totalHotWater += usage;
        }
        foreach (var (flat, meter) in state.Of(MeterType.ColdWater))
        {
            if (!meter.IsValid) flat.Note(NoteCode.ColdWaterDefective);
            flat.ColdWaterUsage += meter.UsageOr(0);
        }

        var heatingGas = BillingEngine.WaterHeatingGas(p, (decimal)totalHotWater);
        var gasPrice = BillingEngine.GasUnitPrice(input, heatingGas);
        var heatingCost = (decimal)heatingGas * gasPrice;
        var heatingPerM3 = totalHotWater > 0 ? heatingCost / (decimal)totalHotWater : 0m;
        var sharedPerM2 = BillingEngine.PerArea(p.GasInvoiceAmount - heatingCost, hotMeters.SharedFloorArea());

        var summary = new BillingSummary
        {
            WaterHeatingCost = p.GasInvoiceAmount, WaterHeatingCostPerM3 = heatingPerM3, HeatingCost = heatingCost,
            HeatingCostPerM2 = BillingEngine.PerArea(heatingCost, hotMeters.FloorArea()), HeatingUnitPrice = heatingPerM3, SharedWaterCostPerM2 = sharedPerM2,
            HotWaterUsage = totalHotWater, HotWaterCityCost = (decimal)totalHotWater * p.WaterUnitPrice, AverageUsagePerM2 = averagePerM2,
            InvoicedGasUsage = heatingGas, InvoicedFloorArea = state.Meters.FloorArea()
        };

        foreach (var flat in state.Flats)
        {
            var heating = (decimal)flat.HotWaterUsage * heatingPerM3;
            var city = (decimal)flat.HotWaterUsage * p.WaterUnitPrice;
            flat.ColdWaterCost = (decimal)flat.ColdWaterUsage * p.WaterUnitPrice;
            decimal shared = 0m, discount = 0m, sharedDiscount = 0m, heatingDiscount = 0m, cityDiscount = 0m;

            if (flat.HasMeters && flat.Input.IsIncludedInShared)
            {
                shared = flat.Has(MeterType.HotWater) ? sharedPerM2 * (decimal)flat.Input.FloorArea : 0m;
                flat.ApplyWaterExemptions(heatingPerM3);
                var (any, full, limit) = flat.MainExemption(MeterType.HotWater);
                if (any && full) discount = Math.Max(shared + heating + city, 0m);
                else if (any)
                {
                    sharedDiscount = Take(shared, ref limit);
                    shared -= sharedDiscount;
                    heatingDiscount = Take(heating, ref limit);
                    cityDiscount = Take(city, ref limit);
                    discount = sharedDiscount + heatingDiscount + cityDiscount;
                }
            }

            // Fatura hesaplanan maliyetten düşükse pay eksi olur; dairenin su ısıtma bedelinden fazlası geri verilmez.
            if (flat.HasMeters && heating > 0 && shared < 0 && -shared > heating)
            {
                shared = -heating;
                sharedDiscount = 0;
                discount -= heatingDiscount;
                heatingDiscount = 0;
            }

            flat.HotWaterHeatingCost = heating - heatingDiscount;
            flat.HotWaterCityCost = city - cityDiscount;
            flat.SharedHotWaterCost = shared;
            flat.Total += shared + sharedDiscount + heating + city + flat.ColdWaterCost;
            flat.AddServiceFee();
            flat.AddExtraCosts();
            flat.Deduct(ExemptionKey.HotWater, discount);
        }
        return state.Complete(summary, gasPrice);
    }

    /// <summary>Kalan muafiyet sınırından bu kaleme düşen indirimi alır.</summary>
    internal static decimal Take(decimal cost, ref decimal limit)
    {
        if (limit <= 0 || cost <= 0) return 0m;
        var taken = Math.Min(cost, limit);
        limit -= taken;
        return taken;
    }
}
