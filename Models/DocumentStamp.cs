using System.ComponentModel.DataAnnotations;
namespace GasStationSystem.Models;
public class DocumentStamp
{
    public int Id { get; set; }
    public int? StationId { get; set; }
    public Station? Station { get; set; }
    public bool IsTradeOfficeStamp { get; set; }
    [Required, MaxLength(500)] public string ImageUrl { get; set; } = string.Empty;
    [Range(40, 500)] public int WidthPx { get; set; } = 140;
    [Range(0, 100)] public int LeftPercent { get; set; } = 70;
    [Range(0, 100)] public int TopPercent { get; set; } = 70;
    public bool IsActive { get; set; } = true;
    public bool IncludeOnOverrideRequests { get; set; } = true;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public string UpdatedByUserId { get; set; } = string.Empty;
}
