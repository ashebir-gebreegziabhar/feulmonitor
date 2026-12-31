using System.ComponentModel.DataAnnotations;
using GasStationSystem.Models;

namespace GasStationSystem.ViewModels;

public class StationFinancialRuleInput
{
    [Required] public List<int> StationIds { get; set; } = new();
    [Range(1, int.MaxValue)] public int FuelTypeId { get; set; }
    public bool ServiceChargeEnabled { get; set; } = true;
    [Range(0, 100000)] public decimal ServiceChargePerLiter { get; set; }
    public bool TaxEnabled { get; set; }
    [Required] public string TaxCalculationMode { get; set; } = TaxCalculationModes.FixedPerLiter;
    [Range(0, 100000)] public decimal TaxPerLiter { get; set; }
    [Range(0, 100)] public decimal TaxRatePercent { get; set; }
    [Required] public DateTime EffectiveFromUtc { get; set; } = DateTime.UtcNow;
    public bool ApplyToAllStations { get; set; }
    public List<StationOption> Stations { get; set; } = new();
    public List<FuelTypeOption> FuelTypes { get; set; } = new();
}

public class StationFinancialConfigurationViewModel
{
    public StationFinancialRuleInput Input { get; set; } = new();
    public List<StationFinancialRule> RecentRules { get; set; } = new();
}

public class FinancialMonitoringFilterViewModel
{
    public string Period { get; set; } = "monthly";
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public int? StationId { get; set; }
    public int? FuelTypeId { get; set; }
    public string TransactionStatus { get; set; } = "Eligible";
    public DateTime RangeFromUtc { get; set; }
    public DateTime RangeToUtcExclusive { get; set; }
    public List<StationOption> Stations { get; set; } = new();
    public List<FuelTypeOption> FuelTypes { get; set; } = new();
    public List<FinancialMonitoringRow> Rows { get; set; } = new();
    public List<FinancialMonitoringRow> ByFuelType { get; set; } = new();
    public decimal NetworkLiters { get; set; }
    public decimal NetworkCalculatedServiceCharges { get; set; }
    public decimal NetworkCollectedServiceCharges { get; set; }
    public decimal NetworkCalculatedTax { get; set; }
    public decimal NetworkCollectedTax { get; set; }
    public decimal NetworkCollectedOverall { get; set; }
    public decimal NetworkOutstandingOverall { get; set; }
    public int NetworkTransactionCount { get; set; }
    public List<string> TrendLabels { get; set; } = new();
    public List<decimal> TrendServiceCharges { get; set; } = new();
    public List<decimal> TrendTaxes { get; set; } = new();
}
