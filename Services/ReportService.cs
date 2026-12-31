using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services.Interfaces;
using GasStationSystem.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace GasStationSystem.Services;

public class ReportService : IReportService
{
    private readonly ApplicationDbContext _db;

    public ReportService(ApplicationDbContext db)
    {
        _db = db;
    }

    public async Task<List<RefillReportRow>> GetReportAsync(RefillReportFilterViewModel filter, List<int>? visibleStationIds)
    {
        var from = filter.From ?? DateTime.UtcNow.AddDays(-30);
        var to = filter.To ?? DateTime.UtcNow;

        var rows = new List<RefillReportRow>();

        // Look up user display names once (operators/reviewers/requesters).
        var userNames = await _db.Users.ToDictionaryAsync(u => u.Id, u => u.FullName);
        string NameOf(string? userId) => userId is not null && userNames.TryGetValue(userId, out var n) ? n : (userId ?? "-");

        // ---- Successful sales + override-approved sales ----
        var transactionsQuery = _db.FuelTransactions
            .Include(t => t.Vehicle)
            .Include(t => t.Station)
            .Include(t => t.Pump)
            .Include(t => t.FuelType)
            .Where(t => t.TransactionDate >= from && t.TransactionDate <= to)
            .AsQueryable();

        if (visibleStationIds is not null) transactionsQuery = transactionsQuery.Where(t => visibleStationIds.Contains(t.StationId));
        if (filter.StationId.HasValue) transactionsQuery = transactionsQuery.Where(t => t.StationId == filter.StationId.Value);
        if (filter.FuelTypeId.HasValue) transactionsQuery = transactionsQuery.Where(t => t.FuelTypeId == filter.FuelTypeId.Value);
        if (!string.IsNullOrWhiteSpace(filter.PlateSearch)) transactionsQuery = transactionsQuery.Where(t => t.Vehicle!.PlateNumber.Contains(filter.PlateSearch));

        var transactions = await transactionsQuery.ToListAsync();

        foreach (var t in transactions)
        {
            var status = t.OverrideRequestId.HasValue ? RefillReportStatus.OverrideApproved : RefillReportStatus.Successful;

            rows.Add(new RefillReportRow
            {
                EventDateTime = t.TransactionDate,
                PlateNumber = t.Vehicle?.PlateNumber ?? "-",
                OwnerOrDepartment = t.Vehicle?.Organization ?? t.Vehicle?.OwnerName ?? "-",
                DriverName = null,
                FuelType = t.FuelType?.Name,
                QuantityDispensed = t.Quantity,
                FuelCost = t.Total,
                ServiceChargePerLiter = t.ServiceChargePerLiter,
                ServiceChargeAmount = t.ServiceChargeAmount,
                StationName = t.Station?.Name,
                PumpNumber = t.Pump?.PumpCode,
                Status = status,
                ApprovalInfo = t.OverrideRequestId.HasValue ? $"Via override #{t.OverrideRequestId}" : null,
                OperatorOrCashier = NameOf(t.OperatorUserId)
            });
        }

        // ---- Pending / Rejected override requests (not yet — or never — turned into a sale) ----
        var overridesQuery = _db.OverrideRequests
            .Include(r => r.Vehicle)
            .Where(r => r.RequestedAt >= from && r.RequestedAt <= to &&
                        (r.Status == OverrideStatus.Pending || r.Status == OverrideStatus.Rejected))
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(filter.PlateSearch)) overridesQuery = overridesQuery.Where(r => r.Vehicle!.PlateNumber.Contains(filter.PlateSearch));

        var overrides = await overridesQuery.ToListAsync();

        foreach (var r in overrides)
        {
            rows.Add(new RefillReportRow
            {
                EventDateTime = r.RequestedAt,
                PlateNumber = r.Vehicle?.PlateNumber ?? "-",
                OwnerOrDepartment = r.Vehicle?.Organization ?? r.Vehicle?.OwnerName ?? "-",
                QuantityDispensed = r.RequestedQuantity,
                Status = r.Status == OverrideStatus.Pending ? RefillReportStatus.PendingApproval : RefillReportStatus.OverrideRejected,
                ApprovalInfo = r.Status == OverrideStatus.Rejected
                    ? $"Rejected by {NameOf(r.ReviewedByUserId)}" + (r.ReviewNotes is not null ? $": {r.ReviewNotes}" : "")
                    : "Awaiting manager review",
                OperatorOrCashier = NameOf(r.RequestedByUserId)
            });
        }

        // ---- Pure blocks (72h restriction hit, no override filed) ----
        var blockedQuery = _db.BlockedRefillAttempts
            .Include(b => b.Vehicle)
            .Where(b => b.AttemptedAt >= from && b.AttemptedAt <= to)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(filter.PlateSearch)) blockedQuery = blockedQuery.Where(b => b.Vehicle!.PlateNumber.Contains(filter.PlateSearch));

        var blocked = await blockedQuery.ToListAsync();

        foreach (var b in blocked)
        {
            rows.Add(new RefillReportRow
            {
                EventDateTime = b.AttemptedAt,
                PlateNumber = b.Vehicle?.PlateNumber ?? "-",
                OwnerOrDepartment = b.Vehicle?.Organization ?? b.Vehicle?.OwnerName ?? "-",
                Status = RefillReportStatus.Blocked,
                RemainingRestrictionDisplay = $"{b.RemainingRestriction.Hours}h {b.RemainingRestriction.Minutes}m",
                OperatorOrCashier = NameOf(b.AttemptedByUserId)
            });
        }

        if (filter.Status.HasValue)
        {
            rows = rows.Where(r => r.Status == filter.Status.Value).ToList();
        }

        return rows.OrderByDescending(r => r.EventDateTime).ToList();
    }
}
