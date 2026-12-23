using System.Reflection;
using FNFMeterStats.Domain.Addresses;
using FNFMeterStats.Domain.Identity;
using FNFMeterStats.Domain.Localization;
using FNFMeterStats.Domain.Resellers;
using FNFMeterStats.Domain.Resellers.Billing;
using FNFMeterStats.Domain.Resellers.Buildings;
using FNFMeterStats.Domain.Resellers.Flats;
using FNFMeterStats.Domain.Resellers.Meters;
using N = Lumo.Billing;

/// <summary>Yeni girdiyi eski varlıklara çevirir, ESKİ hesabı çalıştırır, sonucu yeni biçime taşır. Hiçbir hesap yapmaz.</summary>
static class OldEngine
{
    static int _no = 1;

    sealed class Keys : ILocalizer
    {
        public string this[string key] => key;
        public string this[string key, params LocalizeParameter[] args] => key;
        public string this[string key, Language language, params LocalizeParameter[] args] => key;
        public Dictionary<string, string> Localizations => [];
        public Language CurrentLanguage => Language.Turkish;
    }

    public static N.BillingResult Calculate(N.BillingInput x)
    {
        var tenant = new Tenant(new TenantName("Deneme"));
        var reseller = new Reseller(new ResellerName("Deneme Bayi"), new OpenAddress("Adres"), AccountType.LimitedLiabilityCompany, ResellerType.MainReseller,
            new GsmPhoneNumber("+90 500 000 0000"), new EmailAddress("a@b.test"), new FullName("Deneme Kisi"), tenant);
        var p = x.Parameters;
        var building = new Building(new BuildingName("Deneme Bina"), new FloorArea(100), false, reseller, tenant);
        var flats = new Dictionary<Guid, Flat>();
        foreach (var f in x.Flats)
        {
            var no = Interlocked.Increment(ref _no);
            var flat = new Flat(new FullName("Deneme Kisi"), new FloorArea(f.FloorArea), new FlatNumber("1"), false, false, false,
                f.IsIncludedInShared, f.IsServiceFeeExempt, FlatType.Flat, building, reseller, tenant, new SubscriberNo(SubscriberNo.MinValue + no % 100_000));
            foreach (var m in f.Meters)
            {
                var meter = flat.AddMeter(new MeterNumber("1"), MeterType.GetFromCode(m.Type switch
                {
                    N.MeterType.Electric => "ElectricMeter", N.MeterType.Calorimeter => "Calorimeter", N.MeterType.HotWater => "HotWaterMeter", N.MeterType.ColdWater => "ColdWaterMeter", _ => "HeatShareMeter"
                }), MeterProtocolType.StandardMBus);
                if (m.FirstIndex is { } first) meter.SetFirstIndex(new MeterFirstIndex(first), m.FirstReadingAt);
                if (m.LastIndex is { } last) meter.SetLastIndex(new MeterLastIndex(last), m.LastReadingAt!.Value);
                if (m.IsDefective) meter.MarkAsDefective(x.NowUtc);
                meter.SetMeterSharingType(m.Sharing switch
                {
                    N.SharingType.BuildingAverage => MeterSharingType.CalculateBasedOnTheBuildingAverage, N.SharingType.BuildingHighest => MeterSharingType.CalculateBasedOnTheHighestValueInTheBuilding,
                    N.SharingType.BuildingLowest => MeterSharingType.CalculateBasedOnTheLowestValue, _ => MeterSharingType.None
                });
                if (m.ManipulationRate is { } rate) meter.SetMeterSharingTypeManipulationRate(new ManipulationRate(rate));
                if (m.IsExempt) meter.SetExempt(m.ExemptAmount is { } a ? new ExemptAmount(a) : null);
            }
            flats.Add(f.Id, flat);
        }
        building.AddRangeFlats(flats.Values.ToList());
        var costs = x.ExtraCosts.ToDictionary(c => new BuildingExtraCost(building, new BuildingExtraCostDescription("Gider"), new BuildingExtraCostAmount(c.Amount), c.Sharing switch
        {
            N.ExtraCostSharing.Direct => BuildingExtraCostSharingType.Direct, N.ExtraCostSharing.Equal => BuildingExtraCostSharingType.Equal, _ => BuildingExtraCostSharingType.FloorArea
        }, c.FlatIds.Select(id => flats[id]).ToList(), true, true, tenant, reseller), c => c.Id);
        typeof(Building).GetField("_extraCosts", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(building, costs.Keys.ToList());

        var term = new BillingTerm(new BillingTermName("Deneme"), building, x.NowUtc, x.NowUtc, x.NowUtc.AddDays(-30), new BillingTermParameters
        {
            Region = Region.FixedRate, LowerCalorificValue = new(p.LowerCalorificValue), WaterTemperature = new(p.WaterTemperature), NaturalGasUnitPrice = new(p.GasUnitPrice),
            NaturalGasInvoiceAmount = new(p.GasInvoiceAmount), WaterInvoiceAmount = new(0), WaterUnitPrice = new(p.WaterUnitPrice), ServiceFee = new(p.ServiceFee),
            ManipulationRate = new(p.ManipulationRate), SharedRate = new(p.SharedRate)
        }, x.Term switch { N.TermType.Winter => BillingTermType.WinterTerm, N.TermType.Summer => BillingTermType.SummerTerm, _ => BillingTermType.ResetTerm }, tenant, reseller);

        IBillingTermInvoicesCreator creator = x.Term switch
        {
            N.TermType.Winter => new WinterTermBillingTermInvoicesCreator(new Keys()), N.TermType.Summer => new SummerTermBillingTermInvoicesCreator(new Keys()), _ => new ResetTermBillingTermInvoiceCreator()
        };
        creator.CalculateAsync(term, Language.Turkish, x.GasPriceType == N.GasPriceType.Invoiced ? NaturalGasUnitPriceType.Invoiced : NaturalGasUnitPriceType.Inferred).GetAwaiter().GetResult();

        var ids = flats.ToDictionary(f => f.Value.Id, f => f.Key);
        var s = term.Summary;
        return new N.BillingResult
        {
            GasUnitPrice = term.Parameters.NaturalGasUnitPrice.Value,
            Summary = new N.BillingSummary
            {
                WaterHeatingCost = s.TotalWaterHeatingCost.Value, WaterHeatingCostPerM3 = s.WaterHeatingCostPerM3.Value, HeatingCost = s.TotalHeatingCost.Value, HeatingCostPerM2 = s.HeatingCostPerM3.Value,
                HeatingUnitPrice = s.HeatingCostUnitPrice.Value, SharedGasCost = s.SharedGasCost.Value, SharedWaterCostPerM2 = s.SharedWaterUnitCost.Value, HotWaterUsage = s.HotWaterCityWaterUsage.Value,
                HotWaterCityCost = s.HotWaterCityWaterUsageCost.Value, AverageUsagePerM2 = s.AverageHeatingGasPerM2.Value, InvoicedGasUsage = s.TotalGasUsageInvoiced.Value, InvoicedFloorArea = s.InvoicedFloorAreaSum.Value
            },
            Invoices = term.BillingTermInvoices.Select(i => new N.Invoice
            {
                FlatId = ids[i.BillingTermFlat.Flat.Id], Total = i.TotalAmount.Value, MinimumGasUsage = i.MinimumGasConsumption?.Value ?? 0, GasUsage = i.GasConsumption.Value, GasCost = i.GasConsumptionCost.Value,
                GasAdjustment = i.GasManipulationDifference.Value, GasAdjustmentCost = i.GasManipulationDifferenceCost.Value, SharedGasCost = i.SharedGasCost.Value, HotWaterUsage = i.HotWaterUsage.Value,
                HotWaterCityCost = i.HotWaterCityWaterUsageCost.Value, HotWaterHeatingCost = i.HotWaterHeatingCost.Value, SharedHotWaterCost = i.SharedHotWaterCost.Value, ColdWaterUsage = i.ColdWaterUsage.Value,
                ColdWaterCost = i.ColdWaterUsageCost.Value, ServiceFee = i.ServiceFee.Value, ExemptDiscount = i.ExemptDiscountCost.Value, ExemptShare = i.ExemptSharedCost.Value, ExtraCostsTotal = i.ExtraCostsTotal.Value,
                ExtraCosts = term.BillingTermInvoiceExtraCosts.Where(c => ReferenceEquals(c.BillingTermInvoice, i)).Select(c => new N.InvoiceExtraCost(costs[c.BuildingExtraCost!], c.Amount.Value)).ToList(),
                Notes = i.BillingTermInvoiceNotes.Select(n => new N.InvoiceNote(n.Description.Value.Split('.')[^1] switch
                {
                    "HotWaterDefective" => N.NoteCode.HotWaterDefective, "ColdWaterDefective" => N.NoteCode.ColdWaterDefective, "GasCalculatedByAverageBuildingUsage" => N.NoteCode.BilledByBuildingAverage,
                    "GasCalculatedByLowestUsage" => N.NoteCode.BilledByBuildingLowest, "GasCalculatedByHighestBuildingUsage" => N.NoteCode.BilledByBuildingHighest, "GasCalculatedByMinimum15DegUsage" => N.NoteCode.BilledByMinimumHeating,
                    "CanIncreaseThermostaticValve" => N.NoteCode.CanIncreaseThermostat, "OptimalHeatingEfficiency" => N.NoteCode.EfficientHeating, "HighHeatingInefficiency" => N.NoteCode.HighHeatingUsage,
                    var other => throw new InvalidOperationException("Bilinmeyen not: " + other)
                }, n.DescriptionParameters.TryGetValue("rate", out var r) ? (double)r : null)).ToList()
            }).ToList()
        };
    }
}
