using System.ComponentModel.DataAnnotations;

namespace GasStationSystem.Models;

public static class StationCommentStatuses
{
    public const string Pending = "Pending";
    public const string Reviewed = "Reviewed";
    public static readonly string[] All = { Pending, Reviewed };
}

public class DailyStationComment
{
    public int Id { get; set; }
    public int StationId { get; set; }
    public Station? Station { get; set; }
    public DateTime ReportDate { get; set; }
    [Required, MaxLength(2000)] public string Comment { get; set; } = string.Empty;
    [Required, MaxLength(20)] public string Status { get; set; } = StationCommentStatuses.Pending;
    [Required, MaxLength(450)] public string CreatedByUserId { get; set; } = string.Empty;
    public DateTime SubmittedAt { get; set; } = DateTime.UtcNow;
    [MaxLength(450)] public string? LastEditedByUserId { get; set; }
    public DateTime? LastEditedAt { get; set; }
    [MaxLength(450)] public string? ReviewedByUserId { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public ICollection<DailyStationCommentRevision> Revisions { get; set; } = new List<DailyStationCommentRevision>();
}

public class DailyStationCommentRevision
{
    public int Id { get; set; }
    public int DailyStationCommentId { get; set; }
    public DailyStationComment? DailyStationComment { get; set; }
    [Required, MaxLength(2000)] public string PreviousComment { get; set; } = string.Empty;
    [Required, MaxLength(20)] public string PreviousStatus { get; set; } = StationCommentStatuses.Pending;
    [Required, MaxLength(450)] public string ChangedByUserId { get; set; } = string.Empty;
    public DateTime ChangedAt { get; set; } = DateTime.UtcNow;
}
