using GasStationSystem.Models;
using GasStationSystem.ViewModels;

namespace GasStationSystem.Services.Interfaces;

public interface IStationFinancialRuleService
{
    Task<ApplicableFinancialRule> GetApplicableAsync(int stationId, int fuelTypeId, DateTime? atUtc = null);
    FuelChargeBreakdown CalculateCharges(decimal quantity, decimal unitPrice, decimal discountAmount, ApplicableFinancialRule rule);
    Task<List<StationFinancialRule>> GetHistoryAsync(int? stationId, int? fuelTypeId, List<int>? visibleStationIds = null);
    Task ApplyAsync(StationFinancialRuleInput input, string actorUserId);
}
