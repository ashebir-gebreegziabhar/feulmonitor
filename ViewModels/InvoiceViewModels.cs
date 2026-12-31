namespace GasStationSystem.ViewModels;

public class InvoiceFilterViewModel
{
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public int? StationId { get; set; }
    public string? PlateSearch { get; set; }
    public string? CustomerSearch { get; set; }
    public string? CashierUserId { get; set; }
    public int? FuelTypeId { get; set; }

    public List<StationOption> Stations { get; set; } = new();
    public List<FuelTypeOption> FuelTypes { get; set; } = new();

    public List<GasStationSystem.Models.Invoice> Results { get; set; } = new();
}
