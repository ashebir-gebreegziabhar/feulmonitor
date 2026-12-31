namespace GasStationSystem.ViewModels;

public enum RefillReportStatus
{
    Successful,
    Blocked,
    OverrideApproved,
    OverrideRejected,
    PendingApproval
}

// One unified row per refill "event" — whether it's a completed sale, a request still
// awaiting a manager, a rejected request, or a plain 72-hour block. Feature 4.
public class RefillReportRow
{
    public DateTime EventDateTime { get; set; }
    public string PlateNumber { get; set; } = string.Empty;
    public string OwnerOrDepartment { get; set; } = string.Empty;
    public string? DriverName { get; set; }
    public string? FuelType { get; set; }
    public decimal? QuantityDispensed { get; set; }
    public decimal? FuelCost { get; set; }
    // Snapshot values from the sale itself, so a rate change can never alter past rows.
    public decimal? ServiceChargePerLiter { get; set; }
    public decimal? ServiceChargeAmount { get; set; }
    public string? StationName { get; set; }
    public string? PumpNumber { get; set; }
    public RefillReportStatus Status { get; set; }
    public string? ApprovalInfo { get; set; }
    public string? OperatorOrCashier { get; set; }
    public string? RemainingRestrictionDisplay { get; set; }
}

public class RefillReportFilterViewModel
{
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public int? StationId { get; set; }
    public int? FuelTypeId { get; set; }
    public RefillReportStatus? Status { get; set; }
    public string? PlateSearch { get; set; }

    public List<StationOption> Stations { get; set; } = new();
    public List<FuelTypeOption> FuelTypes { get; set; } = new();

    public List<RefillReportRow> Rows { get; set; } = new();
}
