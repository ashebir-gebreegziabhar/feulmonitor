using System.ComponentModel.DataAnnotations;

namespace GasStationSystem.Models;

public enum VehicleStatus
{
    Active,
    Disabled,
    Blacklisted
}

// Centralized vehicle registry — shared by every station (Module 4).
public class Vehicle
{
    public const string MaximumFuelLimitValidationMessage = "Vehicle registration is not allowed because the Maximum Fuel Limit must be greater than 0 liters.";

    public int Id { get; set; }

    [Required, MaxLength(20)]
    public string PlateNumber { get; set; } = string.Empty;

    [Required, MaxLength(150)]
    public string OwnerName { get; set; } = string.Empty;

    // Encrypted with ASP.NET Core Data Protection before persistence; never logged or indexed.
    [MaxLength(512)]
    public string? FaydaNumberProtected { get; set; }

    [MaxLength(150)]
    public string? Organization { get; set; }

    [MaxLength(100)]
    public string? VehicleType { get; set; } // e.g. Truck, Sedan, Generator

    public int? VehicleCategoryId { get; set; }
    public VehicleCategory? VehicleCategory { get; set; }
    // Null means use the category's current default for the next refill; non-null is an authorized per-vehicle override.
    public int? CustomRestrictionDurationHours { get; set; }
    [MaxLength(500)] public string? Remarks { get; set; }
    public DateTime? LastRefuelingAt { get; set; }
    public DateTime? RestrictionStartedAt { get; set; }
    public DateTime? RestrictionEndsAt { get; set; }
    public bool IsRestricted { get; set; }

    public int FuelTypeId { get; set; }
    public FuelType? FuelType { get; set; }

    /// <summary>Station that registered the vehicle, when registration is station-originated.</summary>
    public int? RegisteredAtStationId { get; set; }

    // Maximum fuel a single refill for this vehicle may dispense.
    [Required(ErrorMessage = MaximumFuelLimitValidationMessage)]
    [Range(typeof(decimal), "0.01", "9999999999999999.99", ErrorMessage = MaximumFuelLimitValidationMessage)]
    [Display(Name = "Maximum Fuel Limit (Liters)")]
    public decimal MaximumFuelLimit { get; set; }

    [MaxLength(150)]
    public string? QrCodeValue { get; set; }

    public VehicleStatus Status { get; set; } = VehicleStatus.Active;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<Driver> Drivers { get; set; } = new List<Driver>();
    public ICollection<FuelTransaction> FuelTransactions { get; set; } = new List<FuelTransaction>();
}

public class Driver
{
    public int Id { get; set; }

    [Required, MaxLength(150)]
    public string FullName { get; set; } = string.Empty;

    [MaxLength(50)]
    public string? LicenseNumber { get; set; }

    [MaxLength(30)]
    public string? Phone { get; set; }

    public int VehicleId { get; set; }
    public Vehicle? Vehicle { get; set; }
}
