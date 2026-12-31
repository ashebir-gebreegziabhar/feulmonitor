using System.ComponentModel.DataAnnotations;

namespace GasStationSystem.Models;

// Feature 3 — Configurable Tank Refill Threshold.
// A single row can scope to any combination of Vehicle / VehicleCategory / FuelType / Station.
// More specific rows win — see RefillThresholdService for the precedence order
// (Vehicle > VehicleCategory > FuelType > Station > none configured = no restriction).
public class RefillThreshold
{
    public int Id { get; set; }

    public int? VehicleId { get; set; }
    public Vehicle? Vehicle { get; set; }

    // Matches Vehicle.VehicleType (e.g. "Truck", "Sedan", "Generator").
    [MaxLength(100)]
    public string? VehicleCategory { get; set; }

    public int? FuelTypeId { get; set; }
    public FuelType? FuelType { get; set; }

    public int? StationId { get; set; }
    public Station? Station { get; set; }

    // The station's tank must retain at least this much stock AFTER dispensing —
    // protects against draining a tank dry on a single refill.
    public decimal MinimumTankLevelAfterRefill { get; set; }

    // Optional hard cap on a single refill's quantity for this scope, regardless of
    // the vehicle's own MaximumFuelLimit.
    public decimal? MaxQuantityPerRefill { get; set; }

    [Required]
    public string CreatedByUserId { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime? UpdatedAt { get; set; }
}
