using GasStationSystem.Models;
using GasStationSystem.ViewModels;

namespace GasStationSystem.Services;

/// <summary>Period resolution shared by every report endpoint so web and mobile never disagree.</summary>
public static class ReportRanges
{
    public static (DateTime From, DateTime ToExclusive) Resolve(string? period, DateTime? from, DateTime? to, DateTime today)
    {
        period = (period ?? "monthly").ToLowerInvariant();
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var start = period switch
        {
            "daily" => today,
            "weekly" => monday,
            "twoweeks" => today.AddDays(-13),
            "monthly" => new DateTime(today.Year, today.Month, 1),
            "twomonths" => today.AddMonths(-2),
            "threemonths" => today.AddMonths(-3),
            "sixmonths" => today.AddMonths(-6),
            "yearly" => new DateTime(today.Year, 1, 1),
            "custom" => (from ?? today.AddDays(-29)).Date,
            _ => new DateTime(today.Year, today.Month, 1)
        };
        var endDate = period == "custom" ? (to ?? today).Date : today;
        return (DateTime.SpecifyKind(start.Date, DateTimeKind.Utc), DateTime.SpecifyKind(endDate.AddDays(1), DateTimeKind.Utc));
    }

    public static int StepDays(TimeSpan span) => span.TotalDays <= 90 ? 1 : 7;

    /// <summary>Dashboard chart buckets: daily up to 31 days, weekly up to 120, then monthly.</summary>
    public static string BucketKind(TimeSpan span) =>
        span.TotalDays <= 31 ? "daily" : span.TotalDays <= 120 ? "weekly" : "monthly";
}

/// <summary>Service-charge and tax aggregation shared by the web monitoring screen and the mobile report.</summary>
public static class FinancialReportMath
{
    public static FinancialMonitoringRow Aggregate(int stationId, string station, int fuelTypeId, string fuel, List<FuelTransaction> rows)
    {
        var liters = rows.Sum(t => t.Quantity);
        var completed = rows.Where(t => t.PaymentStatus == "Completed").ToList();
        var pending = rows.Where(t => t.PaymentStatus == "Pending").ToList();
        var serviceConfigured = liters == 0 ? 0m : rows.Sum(t => t.ConfiguredServiceChargePerLiterSnapshot * t.Quantity) / liters;
        var flatTaxRows = rows.Where(t => t.TaxCalculationModeSnapshot == TaxCalculationModes.FixedPerLiter).ToList();
        var percentTaxRows = rows.Where(t => t.TaxCalculationModeSnapshot == TaxCalculationModes.Percentage).ToList();
        var flatWeight = flatTaxRows.Sum(t => t.Quantity);
        var percentWeight = percentTaxRows.Sum(t => t.Quantity);
        return new FinancialMonitoringRow
        {
            StationId = stationId, StationName = station, FuelTypeId = fuelTypeId, FuelTypeName = fuel,
            TotalLiters = liters, ConfiguredServiceChargePerLiter = serviceConfigured,
            CalculatedServiceCharges = rows.Sum(t => t.ServiceChargeAmount),
            CollectedServiceCharges = completed.Sum(t => t.ServiceChargeAmount),
            ConfiguredTaxPerLiter = flatWeight == 0 ? 0m : flatTaxRows.Sum(t => t.TaxConfiguredValueSnapshot * t.Quantity) / flatWeight,
            ConfiguredTaxRatePercent = percentWeight == 0 ? 0m : percentTaxRows.Sum(t => t.TaxRatePercentSnapshot * t.Quantity) / percentWeight,
            TaxCalculationMode = flatWeight > 0 && percentWeight > 0 ? "Mixed" : percentWeight > 0 ? "Percentage" : "FixedPerLiter",
            TaxEnabledForAnyTransaction = rows.Any(t => t.TaxEnabledSnapshot),
            CalculatedTax = rows.Sum(t => t.TaxAmount), CollectedTax = completed.Sum(t => t.TaxAmount),
            CollectedOverall = completed.Sum(t => t.Total), OutstandingOverall = pending.Sum(t => t.Total),
            TransactionCount = rows.Count
        };
    }
}
