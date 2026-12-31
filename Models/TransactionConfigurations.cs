using System.ComponentModel.DataAnnotations;

namespace GasStationSystem.Models;

public class FuelChargeRule
{
    public int Id { get; set; }
    public int FuelTypeId { get; set; }
    public FuelType? FuelType { get; set; }
    [Range(0, 100000)] public decimal ServiceChargePerLiter { get; set; }
    [Range(0, 100000)] public decimal TaxPerLiter { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    [MaxLength(450)] public string UpdatedByUserId { get; set; } = string.Empty;
}

public class ConfiguredPaymentMethod
{
    public int Id { get; set; }
    [Required, MaxLength(100)] public string Name { get; set; } = string.Empty;
    [MaxLength(30)] public string Category { get; set; } = "Bank"; // Cash, Bank, Mobile, Other
    public bool RequiresReference { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    [MaxLength(450)] public string UpdatedByUserId { get; set; } = string.Empty;
}
