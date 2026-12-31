using GasStationSystem.ViewModels;

namespace GasStationSystem.Services.Interfaces;

public interface IReportService
{
    /// <summary>
    /// Builds the unified refill report by combining FuelTransactions (Successful /
    /// OverrideApproved), OverrideRequests (PendingApproval / Rejected), and
    /// BlockedRefillAttempts (Blocked), then applies the given filters.
    /// visibleStationIds, when set, restricts results to that visible-station set
    /// (Feature 5/6 data isolation) regardless of what the filter itself requests.
    /// </summary>
    Task<List<RefillReportRow>> GetReportAsync(RefillReportFilterViewModel filter, List<int>? visibleStationIds);
}
