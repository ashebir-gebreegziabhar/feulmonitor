using System.ComponentModel.DataAnnotations;

namespace GasStationSystem.ViewModels;

public class DailyStationCommentInput
{
    public int? Id { get; set; }
    [Required(ErrorMessage = "Select a station.")] public int? StationId { get; set; }
    [Required, DataType(DataType.Date)] public DateTime ReportDate { get; set; } = DateTime.UtcNow.Date;
    [Required, StringLength(2000, MinimumLength = 3)] public string Comment { get; set; } = string.Empty;
    public List<StationOption> Stations { get; set; } = new();
}
