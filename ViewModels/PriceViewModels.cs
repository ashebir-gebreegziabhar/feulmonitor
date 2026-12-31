namespace GasStationSystem.ViewModels;

public class StationPriceViewModel
{
    public int StationId { get; set; }
    public string StationName { get; set; } = string.Empty;

    public List<CurrentPriceRow> CurrentPrices { get; set; } = new();
}

public record CurrentPriceRow(int FuelTypeId, string FuelTypeName, decimal CurrentPrice);

public class SetPriceViewModel
{
    public int StationId { get; set; }
    public string StationName { get; set; } = string.Empty;
    public int FuelTypeId { get; set; }
    public string FuelTypeName { get; set; } = string.Empty;
    public decimal CurrentPrice { get; set; }

    public decimal NewPrice { get; set; }
    public DateTime EffectiveDate { get; set; } = DateTime.UtcNow;

    public List<GasStationSystem.Models.StationFuelPrice> History { get; set; } = new();
}
