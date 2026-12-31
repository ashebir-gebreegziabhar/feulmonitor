using System.ComponentModel.DataAnnotations;

namespace GasStationSystem.Models;

// VMV = Vehicle Management & Verification
// Controls how vehicles are verified before a fuel transaction is allowed to proceed.
// Only Super Administrators may create, edit, or deactivate VMV configurations.
public class VmvConfiguration
{
    public int Id { get; set; }

    [Required, MaxLength(150)]
    [Display(Name = "Configuration Name")]
    public string Name { get; set; } = string.Empty;

    [MaxLength(500)]
    [Display(Name = "Description")]
    public string? Description { get; set; }

    // Verification method applied to vehicles at the POS before a sale proceeds.
    [Display(Name = "Verification Method")]
    public VmvVerificationMethod VerificationMethod { get; set; } = VmvVerificationMethod.PlateNumber;


    // When true, a vehicle must have a QR code value on record that matches on scan.
    [Display(Name = "Require QR Code")]
    public bool RequireQrCode { get; set; } = false;

    // When true, a registered driver must be selected / confirmed before fuelling.
    [Display(Name = "Require Driver Verification")]
    public bool RequireDriverVerification { get; set; } = false;

    // Optional: restrict this rule to a single fuel type (null = applies to all).
    [Display(Name = "Restrict to Fuel Type")]
    public int? FuelTypeId { get; set; }
    public FuelType? FuelType { get; set; }

    // Optional: restrict this rule to a single station (null = applies to all stations).
    [Display(Name = "Restrict to Station")]
    public int? StationId { get; set; }
    public Station? Station { get; set; }

    // Optional: restrict to a specific vehicle category (e.g. "Truck").
    [MaxLength(100)]
    [Display(Name = "Vehicle Category")]
    public string? VehicleCategory { get; set; }

    // Priority: when multiple rules match a transaction the highest priority wins.
    [Display(Name = "Priority")]
    public int Priority { get; set; } = 0;

    [Display(Name = "Active")]
    public bool IsActive { get; set; } = true;

    [Required]
    public string CreatedByUserId { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
}

public enum VmvVerificationMethod
{
    PlateNumber = 0, // Default — plate lookup only (existing behaviour)
    QrCode = 2,      // Preserve historical persisted enum value
    DriverPin = 3,
    PlateAndQr = 5,
    Manual = 6
}
