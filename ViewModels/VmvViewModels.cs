using System.ComponentModel.DataAnnotations;
using GasStationSystem.Models;

namespace GasStationSystem.ViewModels;

// Used for both Create and Edit forms.
public class VmvFormViewModel
{
    public int Id { get; set; }

    [Required(ErrorMessage = "Configuration name is required.")]
    [MaxLength(150)]
    [Display(Name = "Configuration Name")]
    public string Name { get; set; } = string.Empty;

    [MaxLength(500)]
    [Display(Name = "Description")]
    public string? Description { get; set; }

    [Display(Name = "Verification Method")]
    public VmvVerificationMethod VerificationMethod { get; set; } = VmvVerificationMethod.PlateNumber;


    [Display(Name = "Require QR Code")]
    public bool RequireQrCode { get; set; }

    [Display(Name = "Require Driver Verification")]
    public bool RequireDriverVerification { get; set; }

    [Display(Name = "Restrict to Fuel Type")]
    public int? FuelTypeId { get; set; }

    [Display(Name = "Restrict to Station")]
    public int? StationId { get; set; }

    [MaxLength(100)]
    [Display(Name = "Vehicle Category")]
    public string? VehicleCategory { get; set; }

    [Display(Name = "Priority (higher = evaluated first)")]
    [Range(0, 9999)]
    public int Priority { get; set; } = 0;

    [Display(Name = "Active")]
    public bool IsActive { get; set; } = true;

    // Dropdown data (not posted back)
    public List<FuelTypeOption> FuelTypes { get; set; } = new();
    public List<StationOption> Stations { get; set; } = new();
}
