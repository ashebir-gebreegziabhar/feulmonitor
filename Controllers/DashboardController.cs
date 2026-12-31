using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services.Interfaces;
using GasStationSystem.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GasStationSystem.Controllers;

[Authorize(Roles = "SuperAdministrator,TradeOfficeController,Operator,Auditor")]
public class DashboardController : Controller
{
    private readonly ApplicationDbContext _db;
    private readonly IStationScopeService _stationScope;
    private readonly IStationPriceService _prices;

    public DashboardController(ApplicationDbContext db, IStationScopeService stationScope, IStationPriceService prices)
    {
        _db = db;
        _stationScope = stationScope;
        _prices = prices;
    }

    // Feature 5/6: Station Administrators/Operators only ever see their assigned
    // station(s) dashboard; Super Administrator/Administrator/Regional Manager/Auditor
    // see everything. A restricted user can now be assigned to more than one station.
    public async Task<IActionResult> Index(DateTime? from, DateTime? to, int? stationId, int? fuelTypeId, int? vehicleCategoryId, string? period)
    {
        var visibleStationIds = await _stationScope.GetVisibleStationIdsAsync(User);

        var todayStart = DateTime.UtcNow.Date;
        var todayEnd = todayStart.AddDays(1);
        period = string.IsNullOrWhiteSpace(period) ? "custom" : period.ToLowerInvariant();
        var rangeStart = (from ?? todayStart.AddDays(-6)).Date;
        var rangeEnd = (to ?? todayStart).Date.AddDays(1);
        if (period == "daily") { rangeStart = todayStart; rangeEnd = todayEnd; }
        else if (period == "weekly") { rangeStart = todayStart.AddDays(-6); rangeEnd = todayEnd; }
        else if (period == "monthly") { rangeStart = new DateTime(todayStart.Year, todayStart.Month, 1); rangeEnd = todayEnd; }
        else period = "custom";
        if (rangeEnd <= rangeStart) rangeEnd = rangeStart.AddDays(1);
        if (stationId.HasValue && visibleStationIds is not null && !visibleStationIds.Contains(stationId.Value)) return Forbid();

        var todaysTransactionsQuery = _db.FuelTransactions
            .Include(t => t.Vehicle)
            .Where(t => t.TransactionDate >= todayStart && t.TransactionDate < todayEnd);
        if (visibleStationIds is not null) todaysTransactionsQuery = todaysTransactionsQuery.Where(t => visibleStationIds.Contains(t.StationId));
        if (stationId.HasValue) todaysTransactionsQuery = todaysTransactionsQuery.Where(t => t.StationId == stationId.Value);
        if (fuelTypeId.HasValue) todaysTransactionsQuery = todaysTransactionsQuery.Where(t => t.FuelTypeId == fuelTypeId.Value);
        if (vehicleCategoryId.HasValue) todaysTransactionsQuery = todaysTransactionsQuery.Where(t => t.Vehicle != null && t.Vehicle.VehicleCategoryId == vehicleCategoryId.Value);
        var todaysTransactions = await todaysTransactionsQuery.ToListAsync();

        var tanksQuery = _db.Tanks.Include(t => t.Station).Include(t => t.FuelType).AsQueryable();
        if (visibleStationIds is not null) tanksQuery = tanksQuery.Where(t => visibleStationIds.Contains(t.StationId));
        if (stationId.HasValue) tanksQuery = tanksQuery.Where(t => t.StationId == stationId.Value);
        if (fuelTypeId.HasValue) tanksQuery = tanksQuery.Where(t => t.FuelTypeId == fuelTypeId.Value);
        var tanks = await tanksQuery.ToListAsync();

        var rangeTransactions = _db.FuelTransactions.Include(t => t.Vehicle).Where(t => t.TransactionDate >= rangeStart && t.TransactionDate < rangeEnd);
        if (visibleStationIds is not null) rangeTransactions = rangeTransactions.Where(t => visibleStationIds.Contains(t.StationId));
        if (stationId.HasValue) rangeTransactions = rangeTransactions.Where(t => t.StationId == stationId.Value);
        if (fuelTypeId.HasValue) rangeTransactions = rangeTransactions.Where(t => t.FuelTypeId == fuelTypeId.Value);
        if (vehicleCategoryId.HasValue) rangeTransactions = rangeTransactions.Where(t => t.Vehicle != null && t.Vehicle.VehicleCategoryId == vehicleCategoryId.Value);
        var transactionRows = await rangeTransactions.Include(t => t.Station).Include(t => t.FuelType).ToListAsync();
        var totalDispensed = transactionRows.Sum(t => t.Quantity);

        IQueryable<FuelPurchase> receipts = _db.FuelPurchases.Include(p => p.Tank).Where(p => p.DeliveryDate >= rangeStart && p.DeliveryDate < rangeEnd);
        if (visibleStationIds is not null) receipts = receipts.Where(p => visibleStationIds.Contains(p.Tank!.StationId));
        if (stationId.HasValue) receipts = receipts.Where(p => p.Tank!.StationId == stationId.Value);
        if (fuelTypeId.HasValue) receipts = receipts.Where(p => p.Tank!.FuelTypeId == fuelTypeId.Value);
        var deliveryRows = await receipts.Include(p => p.Tank!.Station).Include(p => p.Tank!.FuelType).ToListAsync();
        var totalReceived = deliveryRows.Sum(p => p.QuantityDelivered);

        var last7Days = Enumerable.Range(0, 7)
            .Select(offset => todayStart.AddDays(-6 + offset))
            .ToList();

        var revenueByDay = new List<decimal>();
        foreach (var day in last7Days)
        {
            var dayQuery = _db.FuelTransactions.Where(t => t.TransactionDate >= day && t.TransactionDate < day.AddDays(1));
            if (visibleStationIds is not null) dayQuery = dayQuery.Where(t => visibleStationIds.Contains(t.StationId));
            if (stationId.HasValue) dayQuery = dayQuery.Where(t => t.StationId == stationId.Value);
            if (fuelTypeId.HasValue) dayQuery = dayQuery.Where(t => t.FuelTypeId == fuelTypeId.Value);
            var dayRevenue = await dayQuery.SumAsync(t => (decimal?)(t.Quantity * t.UnitPrice)) ?? 0;
            revenueByDay.Add(dayRevenue);
        }

        var allStationsQuery = _db.Stations.AsQueryable();
        var activeStationsQuery = _db.Stations.Where(s => s.IsActive);
        if (visibleStationIds is not null)
        {
            allStationsQuery = allStationsQuery.Where(s => visibleStationIds.Contains(s.Id));
            activeStationsQuery = activeStationsQuery.Where(s => visibleStationIds.Contains(s.Id));
        }

        var overridesQuery = _db.OverrideRequests.Where(r => r.Status == OverrideStatus.Pending);
        if (visibleStationIds is not null)
        {
            var vehicleIdsAtStations = await _db.FuelTransactions.Where(t => visibleStationIds.Contains(t.StationId)).Select(t => t.VehicleId).Distinct().ToListAsync();
            overridesQuery = overridesQuery.Where(r => (r.RequestStationId.HasValue && visibleStationIds.Contains(r.RequestStationId.Value)) || (!r.RequestStationId.HasValue && vehicleIdsAtStations.Contains(r.VehicleId)));
        }
        if (stationId.HasValue) overridesQuery = overridesQuery.Where(r => r.RequestStationId == stationId || (!r.RequestStationId.HasValue && _db.FuelTransactions.Any(t => t.VehicleId == r.VehicleId && t.StationId == stationId.Value)));

        var recentTransactionsQuery = _db.FuelTransactions
            .Include(t => t.Vehicle).Include(t => t.Station)
            .OrderByDescending(t => t.TransactionDate).AsQueryable();
        if (visibleStationIds is not null) recentTransactionsQuery = recentTransactionsQuery.Where(t => visibleStationIds.Contains(t.StationId));
        if (stationId.HasValue) recentTransactionsQuery = recentTransactionsQuery.Where(t => t.StationId == stationId.Value);
        if (fuelTypeId.HasValue) recentTransactionsQuery = recentTransactionsQuery.Where(t => t.FuelTypeId == fuelTypeId.Value);
        if (vehicleCategoryId.HasValue) recentTransactionsQuery = recentTransactionsQuery.Where(t => t.Vehicle != null && t.Vehicle.VehicleCategoryId == vehicleCategoryId.Value);

        // Fuel Sales Pricing Board: always pulls LIVE prices from StationFuelPrices via
        // GetCurrentPriceAsync — never FuelType.PricePerUnit, which is only the original
        // seed value and is never touched by the Prices screen (that was the bug: anyone
        // not scoped to exactly one station saw a value that could never change).
        // - Scoped to exactly one station: that station's own current price.
        // - Scoped to several stations, or unrestricted (Super Admin/Administrator/
        //   Regional Manager/Auditor): the live average across every relevant station,
        //   so a price update always shows up here regardless of role.
        var fuelTypes = await _db.FuelTypes.ToListAsync();
        var pricingStationIds = visibleStationIds
            ?? await _db.Stations.Where(s => s.IsActive).Select(s => s.Id).ToListAsync();

        var priceRows = new List<DashboardPriceRow>();
        foreach (var ft in fuelTypes)
        {
            if (pricingStationIds.Count == 0)
            {
                // No stations at all yet (fresh install) — nothing live to show.
                priceRows.Add(new DashboardPriceRow(ft.Name, ft.PricePerUnit));
                continue;
            }

            decimal total = 0;
            foreach (var pricingStationId in pricingStationIds)
            {
                total += await _prices.GetCurrentPriceAsync(pricingStationId, ft.Id);
            }
            priceRows.Add(new DashboardPriceRow(ft.Name, total / pricingStationIds.Count));
        }

        var vehiclesQuery = _db.Vehicles.AsQueryable();
        if (visibleStationIds is not null)
        {
            var scopedVehicleIds = await _db.FuelTransactions.Where(t => visibleStationIds.Contains(t.StationId)).Select(t => t.VehicleId).Distinct().ToListAsync();
            vehiclesQuery = vehiclesQuery.Where(v => scopedVehicleIds.Contains(v.Id));
        }
        if (vehicleCategoryId.HasValue) vehiclesQuery = vehiclesQuery.Where(v => v.VehicleCategoryId == vehicleCategoryId.Value);
        if (stationId.HasValue)
        {
            var filteredVehicleIds = await _db.FuelTransactions.Where(t => t.StationId == stationId.Value).Select(t => t.VehicleId).Distinct().ToListAsync();
            vehiclesQuery = vehiclesQuery.Where(v => filteredVehicleIds.Contains(v.Id));
        }
        var registered = await vehiclesQuery.CountAsync();
        var restrictedCount = await vehiclesQuery.CountAsync(v => v.IsRestricted && v.RestrictionEndsAt > DateTime.UtcNow);
        var categoryCounts = await vehiclesQuery.Include(v => v.VehicleCategory).GroupBy(v => v.VehicleCategory == null ? "Uncategorized" : v.VehicleCategory.Name).Select(g => new DashboardCategoryCount(g.Key, g.Count())).ToListAsync();
        var overrideStats = _db.OverrideRequests.AsQueryable();
        if (visibleStationIds is not null) { var ids=await _db.FuelTransactions.Where(t=>visibleStationIds.Contains(t.StationId)).Select(t=>t.VehicleId).Distinct().ToListAsync(); overrideStats=overrideStats.Where(r=>(r.RequestStationId.HasValue && visibleStationIds.Contains(r.RequestStationId.Value)) || (!r.RequestStationId.HasValue && ids.Contains(r.VehicleId))); }
        if (stationId.HasValue) overrideStats=overrideStats.Where(r=>r.RequestStationId==stationId || (!r.RequestStationId.HasValue && _db.FuelTransactions.Any(t=>t.VehicleId==r.VehicleId && t.StationId==stationId.Value)));
        if (vehicleCategoryId.HasValue) overrideStats=overrideStats.Where(r=>r.Vehicle!=null && r.Vehicle.VehicleCategoryId==vehicleCategoryId.Value);
        var pendingCount = await overrideStats.CountAsync(r => r.Status == OverrideStatus.Pending);
        var approvedCount = await overrideStats.CountAsync(r => r.Status == OverrideStatus.Approved);
        var rejectedCount = await overrideStats.CountAsync(r => r.Status == OverrideStatus.Rejected);
        var stationRows = tanks.GroupBy(t => new { Station = t.Station?.Name ?? "(unknown)", Fuel = t.FuelType?.Name ?? "(unknown)" }).Select(g => new DashboardStationFuelRow(
            g.Key.Station, g.Key.Fuel,
            deliveryRows.Where(d => d.Tank?.StationId == g.First().StationId && d.Tank?.FuelTypeId == g.First().FuelTypeId).Sum(d => d.QuantityDelivered),
            transactionRows.Where(t => t.StationId == g.First().StationId && t.FuelTypeId == g.First().FuelTypeId).Sum(t => t.Quantity),
            g.Sum(t => t.CurrentLevel), transactionRows.Count(t => t.StationId == g.First().StationId && t.FuelTypeId == g.First().FuelTypeId))).ToList();

        var model = new DashboardViewModel
        {
            TodaysSalesRevenue = todaysTransactions.Sum(t => t.Quantity * t.UnitPrice),
            TodaysSalesVolume = todaysTransactions.Sum(t => t.Quantity),
            ActiveStationsCount = await activeStationsQuery.CountAsync(),
            TotalStationsCount = await allStationsQuery.CountAsync(),
            PendingOverridesCount = await overridesQuery.CountAsync(),
            TotalVehiclesServedToday = todaysTransactions.Select(t => t.VehicleId).Distinct().Count(),
            TotalVehiclesRegistered = registered,
            RestrictedVehiclesCount = restrictedCount,
            EligibleVehiclesCount = Math.Max(0, registered - restrictedCount),
            ApprovedOverridesCount = approvedCount,
            RejectedOverridesCount = rejectedCount,
            TotalFuelReceived = totalReceived,
            TotalFuelDispensed = totalDispensed,
            TotalFuelRemaining = tanks.Sum(t => t.CurrentLevel),
            ServiceChargesCollectedInRange = transactionRows.Where(t => t.PaymentStatus == "Completed").Sum(t => t.ServiceChargeAmount),
            TaxesCollectedInRange = transactionRows.Where(t => t.PaymentStatus == "Completed").Sum(t => t.TaxAmount),
            FromDate = rangeStart,
            ToDate = rangeEnd.AddDays(-1),
            FilterStationId = stationId,
            FilterFuelTypeId = fuelTypeId,
            FilterVehicleCategoryId = vehicleCategoryId,
            Period = period,
            FilterVehicleCategories = await _db.VehicleCategories.Where(c => c.IsActive).OrderBy(c => c.Name).Select(c => new VehicleCategoryOption(c.Id, c.Name)).ToListAsync(),
            FilterStations = await allStationsQuery.Select(s => new StationOption(s.Id, s.Name)).ToListAsync(),
            FilterFuelTypes = await _db.FuelTypes.Select(f => new FuelTypeOption(f.Id, f.Name, f.PricePerUnit)).ToListAsync(),
            CategoryCounts = categoryCounts,
            StationFuelRows = stationRows,
            BlockedVehiclesCount = restrictedCount,
            TankLevels = tanks.Select(t => new TankLevelSummary(
                t.Station?.Name ?? "(unknown)", t.TankCode, t.FuelType?.Name ?? "(unknown)",
                t.CurrentLevel, t.Capacity, t.IsBelowThreshold, t.CurrentLevel <= t.LowStockThreshold / 2)).ToList(),
            RecentTransactions = await recentTransactionsQuery.Take(10).ToListAsync(),
            FuelPrices = priceRows,
            PricingStationCount = pricingStationIds.Count,
            ChartLabels = last7Days.Select(d => d.ToString("MMM dd")).ToList(),
            ChartRevenue = revenueByDay
        };

        return View(model);
    }

    // Vehicles whose most recent transaction (within the visible station scope, if any)
    // is still inside the 72-hour window.
    private async Task<int> ComputeBlockedVehicleCount(List<int>? visibleStationIds)
    {
        var cutoff = DateTime.UtcNow.AddHours(-72);

        var query = _db.FuelTransactions.AsQueryable();
        if (visibleStationIds is not null) query = query.Where(t => visibleStationIds.Contains(t.StationId));

        var lastTransactionPerVehicle = await query
            .GroupBy(t => t.VehicleId)
            .Select(g => g.Max(t => t.TransactionDate))
            .ToListAsync();

        return lastTransactionPerVehicle.Count(d => d > cutoff);
    }
}
