using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services;
using GasStationSystem.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GasStationSystem.Controllers.Api;

/// <summary>
/// Role dashboard metrics for the mobile home screen. All figures respect the caller's
/// station scope and use the same snapshotted sale fields as the web dashboard.
/// </summary>
[Route("api/mobile/dashboard")]
[Authorize(Policy = "MobilePermission:" + Models.MobilePermissionKeys.DashboardView)]
public class MobileDashboardController : MobileApiBaseController
{
    public MobileDashboardController(ApplicationDbContext db, IStationScopeService stationScope, IAuditService audit,
        UserManager<ApplicationUser> users) : base(db, stationScope, audit, users) { }

    [HttpGet]
    public async Task<IActionResult> Index([FromQuery] string? period, [FromQuery] DateTime? from, [FromQuery] DateTime? to,
        [FromQuery] int? stationId, [FromQuery] int? fuelTypeId, [FromQuery] int? vehicleCategoryId)
    {
        var today = DateTime.UtcNow.Date;
        period = (period ?? "daily").ToLowerInvariant();
        var (rangeStart, rangeEndExclusive) = ReportRanges.Resolve(period, from, to, today);
        if (rangeEndExclusive <= rangeStart) return BadRequestError("The report end date must be on or after its start date.");

        var visible = await VisibleStationIdsAsync();
        if (stationId is > 0)
        {
            if (visible is not null && !visible.Contains(stationId.Value)) return Forbidden();
        }

        IQueryable<FuelTransaction> Scoped(DateTime start, DateTime end)
        {
            var q = Db.FuelTransactions.AsNoTracking().Include(t => t.Vehicle).Include(t => t.Station).Include(t => t.FuelType)
                .Where(t => t.TransactionDate >= start && t.TransactionDate < end);
            if (visible is not null) q = q.Where(t => visible.Contains(t.StationId));
            if (stationId is > 0) q = q.Where(t => t.StationId == stationId.Value);
            if (fuelTypeId is > 0) q = q.Where(t => t.FuelTypeId == fuelTypeId.Value);
            if (vehicleCategoryId is > 0) q = q.Where(t => t.Vehicle != null && t.Vehicle.VehicleCategoryId == vehicleCategoryId.Value);
            return q;
        }

        var transactions = await Scoped(rangeStart, rangeEndExclusive).OrderBy(t => t.TransactionDate).ToListAsync();
        var span = rangeEndExclusive - rangeStart;
        var previousStart = rangeStart - span;
        var previous = await Scoped(previousStart, rangeStart).ToListAsync();

        decimal Revenue(IEnumerable<FuelTransaction> rows) => rows.Where(t => t.PaymentStatus == "Completed").Sum(t => t.Total);
        decimal FuelSales(IEnumerable<FuelTransaction> rows) => rows.Where(t => t.PaymentStatus == "Completed").Sum(t => t.Quantity * t.UnitPrice);
        decimal Litres(IEnumerable<FuelTransaction> rows) => rows.Sum(t => t.Quantity);
        var completed = transactions.Where(t => t.PaymentStatus == "Completed").ToList();
        var periodRevenue = Revenue(transactions);
        var previousRevenue = Revenue(previous);

        var kind = ReportRanges.BucketKind(span);
        var labels = new List<string>();
        var revenueSeries = new List<decimal>();
        var litreSeries = new List<decimal>();
        var txSeries = new List<int>();
        if (kind == "monthly")
        {
            var cursor = new DateTime(rangeStart.Year, rangeStart.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            while (cursor < rangeEndExclusive)
            {
                var next = cursor.AddMonths(1);
                var bucket = transactions.Where(t => t.TransactionDate >= cursor && t.TransactionDate < next).ToList();
                labels.Add(cursor.ToString("MMM yy"));
                revenueSeries.Add(Revenue(bucket));
                litreSeries.Add(Litres(bucket));
                txSeries.Add(bucket.Count);
                cursor = next;
            }
        }
        else
        {
            var step = kind == "weekly" ? 7 : 1;
            for (var day = rangeStart.Date; day < rangeEndExclusive; day = day.AddDays(step))
            {
                var next = day.AddDays(step) < rangeEndExclusive ? day.AddDays(step) : rangeEndExclusive;
                var bucket = transactions.Where(t => t.TransactionDate >= day && t.TransactionDate < next).ToList();
                labels.Add(day.ToString("MMM d"));
                revenueSeries.Add(Revenue(bucket));
                litreSeries.Add(Litres(bucket));
                txSeries.Add(bucket.Count);
            }
        }

        var paymentMethods = transactions
            .GroupBy(t => new { t.PaymentMethodName, t.PaymentMethodCategory })
            .Select(g => new { name = g.Key.PaymentMethodName, category = g.Key.PaymentMethodCategory, count = g.Count(), amount = Revenue(g) })
            .OrderByDescending(x => x.amount).ToList();

        var fuelBreakdown = transactions
            .GroupBy(t => new { t.FuelTypeId, Name = t.FuelType?.Name ?? "(unknown)" })
            .Select(g => new { fuelTypeId = g.Key.FuelTypeId, fuelType = g.Key.Name, litres = Litres(g), revenue = Revenue(g), transactions = g.Count() })
            .OrderByDescending(x => x.litres).ToList();

        var stationBreakdown = transactions
            .GroupBy(t => new { t.StationId, Name = t.Station?.Name ?? "(unknown)" })
            .Select(g => new { stationId = g.Key.StationId, stationName = g.Key.Name, litres = Litres(g), revenue = Revenue(g), transactions = g.Count() })
            .OrderByDescending(x => x.revenue).ToList();

        var tanksQuery = Db.Tanks.AsNoTracking().Include(t => t.Station).Include(t => t.FuelType).AsQueryable();
        if (visible is not null) tanksQuery = tanksQuery.Where(t => visible.Contains(t.StationId));
        if (stationId is > 0) tanksQuery = tanksQuery.Where(t => t.StationId == stationId.Value);
        if (fuelTypeId is > 0) tanksQuery = tanksQuery.Where(t => t.FuelTypeId == fuelTypeId.Value);
        var tanks = await tanksQuery.ToListAsync();

        var deliveriesQuery = Db.FuelPurchases.AsNoTracking().Include(p => p.Tank).Where(p => p.DeliveryDate >= rangeStart && p.DeliveryDate < rangeEndExclusive);
        if (visible is not null) deliveriesQuery = deliveriesQuery.Where(p => visible.Contains(p.Tank!.StationId));
        if (stationId is > 0) deliveriesQuery = deliveriesQuery.Where(p => p.Tank!.StationId == stationId.Value);
        var deliveries = await deliveriesQuery.ToListAsync();

        var overridesQuery = Db.OverrideRequests.AsNoTracking().Where(r => r.RequestedAt >= rangeStart && r.RequestedAt < rangeEndExclusive);
        if (visible is not null) overridesQuery = overridesQuery.Where(r => r.RequestStationId.HasValue && visible.Contains(r.RequestStationId.Value)
            || (!r.RequestStationId.HasValue && Db.FuelTransactions.Any(t => t.VehicleId == r.VehicleId && visible.Contains(t.StationId))));
        if (stationId is > 0) overridesQuery = overridesQuery.Where(r => r.RequestStationId == stationId.Value);
        var overrides = await overridesQuery.ToListAsync();

        var vehiclesQuery = Db.Vehicles.AsNoTracking().AsQueryable();
        if (visible is not null)
        {
            var vehicleIds = await Db.FuelTransactions.Where(t => visible.Contains(t.StationId)).Select(t => t.VehicleId).Distinct().ToListAsync();
            vehiclesQuery = vehiclesQuery.Where(v => vehicleIds.Contains(v.Id));
        }
        if (stationId is > 0)
        {
            var ids = await Db.FuelTransactions.Where(t => t.StationId == stationId.Value).Select(t => t.VehicleId).Distinct().ToListAsync();
            vehiclesQuery = vehiclesQuery.Where(v => ids.Contains(v.Id));
        }
        if (vehicleCategoryId is > 0) vehiclesQuery = vehiclesQuery.Where(v => v.VehicleCategoryId == vehicleCategoryId.Value);
        var registeredVehicles = await vehiclesQuery.CountAsync();
        var restrictedVehicles = await vehiclesQuery.CountAsync(v => v.IsRestricted && v.RestrictionEndsAt > DateTime.UtcNow);

        var todayStart = DateTime.UtcNow.Date;
        var todayQuery = Scoped(todayStart, todayStart.AddDays(1));
        var todayRows = await todayQuery.ToListAsync();

        var stationsQuery = Db.Stations.AsNoTracking().AsQueryable();
        if (visible is not null) stationsQuery = stationsQuery.Where(s => visible.Contains(s.Id));
        var stations = await stationsQuery.OrderBy(s => s.Name).Select(s => new { s.Id, s.Name, s.IsActive }).ToListAsync();
        var fuelTypes = await Db.FuelTypes.AsNoTracking().OrderBy(f => f.Name).Select(f => new { f.Id, f.Name, f.PricePerUnit }).ToListAsync();
        var categories = await Db.VehicleCategories.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.Name).Select(c => new { c.Id, c.Name }).ToListAsync();

        var recent = transactions.OrderByDescending(t => t.TransactionDate).Take(10).Select(t => new
        {
            t.Id, t.TransactionDate, t.ReceiptNumber, plateNumber = t.Vehicle?.PlateNumber,
            stationName = t.Station?.Name, fuelType = t.FuelType?.Name, t.Quantity, t.UnitPrice, total = t.Total,
            serviceCharge = t.ServiceChargeAmount, tax = t.TaxAmount, paymentMethod = t.PaymentMethodName, t.PaymentStatus
        }).ToList();

        return Ok(new
        {
            period,
            rangeStartUtc = rangeStart,
            rangeEndUtc = rangeEndExclusive.AddTicks(-1),
            bucket = kind,
            summary = new
            {
                revenue = periodRevenue,
                fuelSales = FuelSales(transactions),
                serviceCharges = completed.Sum(t => t.ServiceChargeAmount),
                taxes = completed.Sum(t => t.TaxAmount),
                litres = Litres(transactions),
                transactions = transactions.Count,
                completedTransactions = completed.Count,
                pendingTransactions = transactions.Count(t => t.PaymentStatus == "Pending"),
                averageTicket = completed.Count == 0 ? 0m : Math.Round(periodRevenue / completed.Count, 2),
                vehiclesServed = transactions.Select(t => t.VehicleId).Distinct().Count(),
                revenueChangePercent = previousRevenue == 0 ? (decimal?)null
                    : Math.Round((periodRevenue - previousRevenue) / previousRevenue * 100m, 1),
                previousRevenue,
                deliveredLitres = deliveries.Sum(p => p.QuantityDelivered)
            },
            today = new
            {
                revenue = Revenue(todayRows),
                litres = Litres(todayRows),
                transactions = todayRows.Count,
                vehiclesServed = todayRows.Select(t => t.VehicleId).Distinct().Count()
            },
            vehicles = new
            {
                registered = registeredVehicles,
                restricted = restrictedVehicles,
                eligible = Math.Max(0, registeredVehicles - restrictedVehicles)
            },
            overrides = new
            {
                pending = overrides.Count(r => r.Status == OverrideStatus.Pending),
                approved = overrides.Count(r => r.Status == OverrideStatus.Approved),
                rejected = overrides.Count(r => r.Status == OverrideStatus.Rejected),
                total = overrides.Count
            },
            tanks = new
            {
                total = tanks.Count,
                lowStock = tanks.Count(t => t.CurrentLevel <= t.LowStockThreshold),
                criticalStock = tanks.Count(t => t.CurrentLevel <= t.LowStockThreshold / 2),
                totalCapacity = tanks.Sum(t => t.Capacity),
                currentLevel = tanks.Sum(t => t.CurrentLevel),
                levels = tanks.OrderBy(t => t.CurrentLevel).Take(10).Select(t => new
                {
                    t.Id, t.TankCode, stationName = t.Station?.Name, fuelType = t.FuelType?.Name,
                    t.CurrentLevel, t.Capacity, t.LowStockThreshold,
                    isLow = t.CurrentLevel <= t.LowStockThreshold,
                    isCritical = t.CurrentLevel <= t.LowStockThreshold / 2
                })
            },
            chart = new { labels, revenue = revenueSeries, litres = litreSeries, transactions = txSeries },
            paymentMethods,
            fuelBreakdown,
            stationBreakdown,
            recentTransactions = recent,
            filters = new { stations, fuelTypes, vehicleCategories = categories }
        });
    }
}
