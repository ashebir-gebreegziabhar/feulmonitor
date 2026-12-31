using System.ComponentModel.DataAnnotations;

namespace GasStationSystem.Models;

public class OverrideRequestAttachment
{
    public int Id { get; set; }

    public int OverrideRequestId { get; set; }
    public OverrideRequest? OverrideRequest { get; set; }

    [Required, MaxLength(255)]
    public string OriginalFileName { get; set; } = string.Empty;

    [Required, MaxLength(100)]
    public string StoredFileName { get; set; } = string.Empty;

    [Required, MaxLength(150)]
    public string ContentType { get; set; } = "application/octet-stream";

    public long FileSizeBytes { get; set; }

    [Required, MaxLength(450)]
    public string UploadedByUserId { get; set; } = string.Empty;

    public DateTime UploadedAtUtc { get; set; } = DateTime.UtcNow;
}
