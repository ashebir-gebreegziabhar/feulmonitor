using System.ComponentModel.DataAnnotations;
using GasStationSystem.Models;

namespace GasStationSystem.ViewModels;

public class StampManagementViewModel
{
    public DocumentStamp Stamp { get; set; } = new();
    public Station? Station { get; set; }
    public List<StampLayoutInput> Layouts { get; set; } = new();
}

public class StampLayoutInput
{
    public string DocumentType { get; set; } = "Invoice";
    public string PaperSize { get; set; } = "A4";
    public string Placement { get; set; } = "Bottom";
    public string Alignment { get; set; } = "Center";
    [Range(10, 190)] public decimal WidthMm { get; set; } = 38;
    [Range(8, 120)] public decimal HeightMm { get; set; } = 22;
    [Range(0, 30)] public decimal SpacingMm { get; set; } = 4;
    [Range(0, 30)] public decimal MarginTopMm { get; set; } = 2;
    [Range(0, 30)] public decimal MarginBottomMm { get; set; } = 2;
    [Range(0, 30)] public decimal MarginLeftMm { get; set; } = 2;
    [Range(0, 30)] public decimal MarginRightMm { get; set; } = 2;
}
