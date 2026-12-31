using System.ComponentModel.DataAnnotations;

namespace GasStationSystem.Models;

public enum ReceiptPaperWidth
{
    Thermal58mm,
    Thermal80mm,
    A4
}

// One row per station, or a single StationId == null row acting as the system-wide
// default that a station falls back to until it's given its own override.
public class ReceiptSettings
{
    public int Id { get; set; }

    public int? StationId { get; set; }
    public Station? Station { get; set; }

    [MaxLength(150)]
    public string CompanyName { get; set; } = "Gas Station Company";

    [MaxLength(500)]
    public string? CompanyLogoUrl { get; set; }

    [MaxLength(250)]
    public string? DisplayAddress { get; set; }

    [MaxLength(50)]
    public string? DisplayPhone { get; set; }

    [MaxLength(150)]
    public string? DisplayEmail { get; set; }

    [MaxLength(150)]
    public string? Website { get; set; }

    [MaxLength(50)]
    public string? TaxNumber { get; set; }

    [MaxLength(300)]
    public string? FooterMessage { get; set; } = "Thank you for choosing our fuel station. We appreciate your business and look forward to serving you again.";

    [MaxLength(150)]
    public string? ThankYouMessage { get; set; } = "Thank you for your visit!";

    [MaxLength(300)]
    public string? ReturnPolicy { get; set; }

    public bool ShowQrCode { get; set; } = false;

    public ReceiptPaperWidth PaperWidth { get; set; } = ReceiptPaperWidth.Thermal80mm;

    public int FontSizePt { get; set; } = 11;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public string? UpdatedByUserId { get; set; }
}
