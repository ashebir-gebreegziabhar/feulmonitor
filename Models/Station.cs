using System.ComponentModel.DataAnnotations;

namespace GasStationSystem.Models;

public class Station
{
    public int Id { get; set; }

    [Required, MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(20)]
    public string? StationCode { get; set; }

    [MaxLength(100)]
    public string? Region { get; set; }

    [MaxLength(100)]
    public string? City { get; set; }

    [MaxLength(250)]
    public string? Address { get; set; }

    // Geographic coordinates for Google Maps integration — captured during registration
    // (map picker or manual entry) and used for viewing/tracking, directions, and
    // reporting. Nullable: older/legacy stations may not have coordinates set yet.
    public decimal? Latitude { get; set; }
    public decimal? Longitude { get; set; }

    public bool HasCoordinates => Latitude.HasValue && Longitude.HasValue;

    [MaxLength(50)]
    public string? Phone { get; set; }

    [MaxLength(150)]
    public string? Email { get; set; }

    // The Station Administrator assigned to run this station (Feature: Assign Station Administrators).
    public string? ManagerUserId { get; set; }
    public ApplicationUser? Manager { get; set; }

    // Tax rate applied to invoices billed at this station (Billing System — configurable tax).
    public decimal TaxRatePercent { get; set; } = 0;

    public bool IsActive { get; set; } = true;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<Pump> Pumps { get; set; } = new List<Pump>();
    public ICollection<Tank> Tanks { get; set; } = new List<Tank>();
}

public class FuelType
{
    public int Id { get; set; }

    [Required, MaxLength(50)]
    public string Name { get; set; } = string.Empty; // e.g. "Petrol", "Diesel", "Premium"

    [MaxLength(10)]
    public string Unit { get; set; } = "Liters";

    public decimal PricePerUnit { get; set; }
}

public class Tank
{
    public int Id { get; set; }

    public int StationId { get; set; }
    public Station? Station { get; set; }

    public int FuelTypeId { get; set; }
    public FuelType? FuelType { get; set; }

    [Required, MaxLength(50)]
    public string TankCode { get; set; } = string.Empty;

    public decimal Capacity { get; set; }
    public decimal CurrentLevel { get; set; }

    // Module 8 — Low Stock Alerts
    public decimal LowStockThreshold { get; set; } = 500;

    public bool IsBelowThreshold => CurrentLevel <= LowStockThreshold;
}

public class Pump
{
    public int Id { get; set; }

    public int StationId { get; set; }
    public Station? Station { get; set; }

    [Required, MaxLength(50)]
    public string PumpCode { get; set; } = string.Empty;

    public int TankId { get; set; }
    public Tank? Tank { get; set; }

    public bool IsOperational { get; set; } = true;
}
