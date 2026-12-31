namespace GasStationSystem.ViewModels;

public class ThresholdFormViewModel
{
    public int? VehicleId { get; set; }
    public string? VehicleCategory { get; set; }
    public int? FuelTypeId { get; set; }
    public int? StationId { get; set; }

    public decimal MinimumTankLevelAfterRefill { get; set; }
    public decimal? MaxQuantityPerRefill { get; set; }

    public List<VehicleOption> Vehicles { get; set; } = new();
    public List<StationOption> Stations { get; set; } = new();
    public List<FuelTypeOption> FuelTypes { get; set; } = new();
}

public record VehicleOption(int Id, string PlateNumber);
