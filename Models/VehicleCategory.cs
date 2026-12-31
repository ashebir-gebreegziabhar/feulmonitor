using System.ComponentModel.DataAnnotations;

namespace GasStationSystem.Models;

public class VehicleCategory
{
    public int Id { get; set; }
    [Required, MaxLength(100)] public string Name { get; set; } = string.Empty;
    [MaxLength(300)] public string? Description { get; set; }
    [Range(1, 15 * 24)] public int RestrictionDurationHours { get; set; }
    public bool IsSystemCategory { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public ICollection<Vehicle> Vehicles { get; set; } = new List<Vehicle>();
}

public class VehicleCategoryRuleHistory
{
    public int Id { get; set; }
    public int VehicleCategoryId { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    public string? PreviousDescription { get; set; }
    public string? NewDescription { get; set; }
    public int? PreviousDurationHours { get; set; }
    public int NewDurationHours { get; set; }
    public string ChangedByUserId { get; set; } = string.Empty;
    public DateTime ChangedAt { get; set; } = DateTime.UtcNow;
    public string? ChangeType { get; set; }
}
