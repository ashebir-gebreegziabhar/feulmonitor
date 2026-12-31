using System.ComponentModel.DataAnnotations;

namespace GasStationSystem.Models;

public class StampDocumentLayout
{
    public int Id { get; set; }
    public int DocumentStampId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public DocumentStamp? DocumentStamp { get; set; }
    [Required, MaxLength(30)] public string DocumentType { get; set; } = "Invoice"; // Invoice, OverrideRequest, TradeOfficeResponse
    [Required, MaxLength(2)] public string PaperSize { get; set; } = "A4"; // A4/A5
    [Required, MaxLength(8)] public string Placement { get; set; } = "Bottom"; // Top/Bottom/Both
    [Required, MaxLength(8)] public string Alignment { get; set; } = "Center"; // centered station and Trade Office stamps
    [Range(10, 190)] public decimal WidthMm { get; set; } = 38;
    [Range(8, 120)] public decimal HeightMm { get; set; } = 22;
    [Range(0, 30)] public decimal SpacingMm { get; set; } = 4;
    [Range(0, 30)] public decimal MarginTopMm { get; set; } = 2;
    [Range(0, 30)] public decimal MarginBottomMm { get; set; } = 2;
    [Range(0, 30)] public decimal MarginLeftMm { get; set; } = 2;
    [Range(0, 30)] public decimal MarginRightMm { get; set; } = 2;
}
