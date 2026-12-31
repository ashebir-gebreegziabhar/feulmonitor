namespace GasStationSystem.ViewModels;

public class TankBalanceRow
{
    public int TankId { get; set; }
    public string TankCode { get; set; } = string.Empty;
    public string FuelTypeName { get; set; } = string.Empty;
    public string StationName { get; set; } = string.Empty;
    public decimal Capacity { get; set; }
    public decimal CurrentLevel { get; set; }
    public decimal OpeningStockToday { get; set; }
    public decimal ReceivedToday { get; set; }
    public decimal SoldToday { get; set; }
    public decimal SoldThisMonth { get; set; }
    public bool IsLowStock { get; set; }
    public bool IsCriticalStock { get; set; }
}

public class RecordDeliveryViewModel
{
    public int TankId { get; set; }
    public decimal QuantityDelivered { get; set; }
    public decimal CostPerUnit { get; set; }
    public string? SupplierName { get; set; }
    public string? DeliveryReferenceNumber { get; set; }
    public string? Remarks { get; set; }

    public List<TankOption> Tanks { get; set; } = new();
}

public record TankOption(int Id, string Label);
