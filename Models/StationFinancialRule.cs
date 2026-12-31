using System.ComponentModel.DataAnnotations;

namespace GasStationSystem.Models;

/// <summary>Append-only effective-dated financial configuration for a station/fuel pair.</summary>
public class StationFinancialRule
{
    public int Id { get; set; }
    public int StationId { get; set; }
    public Station? Station { get; set; }
    public int FuelTypeId { get; set; }
    public FuelType? FuelType { get; set; }

    public bool ServiceChargeEnabled { get; set; } = true;
    [Range(0, 100000)] public decimal ServiceChargePerLiter { get; set; }

    public bool TaxEnabled { get; set; }
    [MaxLength(30)] public string TaxCalculationMode { get; set; } = "FixedPerLiter";
    [Range(0, 100000)] public decimal TaxPerLiter { get; set; }
    [Range(0, 100)] public decimal TaxRatePercent { get; set; }

    public DateTime EffectiveFromUtc { get; set; }
    public DateTime? EffectiveToUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    [Required, MaxLength(450)] public string CreatedByUserId { get; set; } = string.Empty;
}

public static class TaxCalculationModes
{
    public const string FixedPerLiter = "FixedPerLiter";
    public const string Percentage = "Percentage";
    public static readonly string[] All = { FixedPerLiter, Percentage };
}

public record ApplicableFinancialRule(
    int? RuleId,
    bool ServiceChargeEnabled,
    decimal ConfiguredServiceChargePerLiter,
    bool TaxEnabled,
    string TaxCalculationMode,
    decimal TaxPerLiter,
    decimal TaxRatePercent);

/// <summary>Result of pricing one sale: subtotal − discount + service charge + tax = total payable.</summary>
public record FuelChargeBreakdown(
    decimal FuelSubtotal,
    decimal DiscountAmount,
    decimal TaxableBase,
    decimal ServiceChargePerLiter,
    decimal ServiceChargeAmount,
    decimal TaxPerLiter,
    decimal TaxAmount,
    decimal TotalPayable);

public class FinancialMonitoringRow
{
    public int StationId { get; set; }
    public string StationName { get; set; } = string.Empty;
    public int FuelTypeId { get; set; }
    public string FuelTypeName { get; set; } = string.Empty;
    public decimal TotalLiters { get; set; }
    public decimal ConfiguredServiceChargePerLiter { get; set; }
    public decimal CalculatedServiceCharges { get; set; }
    public decimal CollectedServiceCharges { get; set; }
    public decimal ConfiguredTaxPerLiter { get; set; }
    public decimal ConfiguredTaxRatePercent { get; set; }
    public string TaxCalculationMode { get; set; } = TaxCalculationModes.FixedPerLiter;
    public bool TaxEnabledForAnyTransaction { get; set; }
    public decimal CalculatedTax { get; set; }
    public decimal CollectedTax { get; set; }
    public decimal CollectedOverall { get; set; }
    public decimal OutstandingOverall { get; set; }
    public int TransactionCount { get; set; }
}
