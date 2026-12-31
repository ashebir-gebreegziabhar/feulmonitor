using System.ComponentModel.DataAnnotations;

namespace GasStationSystem.Models;

// Feature 2 — Station-Specific Fuel Price Management.
// Every price change is a new row (never updated in place), which gives us the
// full price history for free: query by StationId+FuelTypeId, order by EffectiveDate.
public class StationFuelPrice
{
    public int Id { get; set; }

    public int StationId { get; set; }
    public Station? Station { get; set; }

    public int FuelTypeId { get; set; }
    public FuelType? FuelType { get; set; }

    public decimal PreviousPrice { get; set; }

    public decimal NewPrice { get; set; }

    // Supports future scheduled price updates: a row with EffectiveDate in the future
    // is stored now but only becomes "current" once that date arrives.
    public DateTime EffectiveDate { get; set; } = DateTime.UtcNow;

    [Required]
    public string ChangedByUserId { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
