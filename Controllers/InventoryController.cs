using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services.Interfaces;
using GasStationSystem.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GasStationSystem.Controllers;

// Super Admin and assigned Trade Office Controllers may inspect deliveries; only Trade Office records them.
[Authorize(Roles = "SuperAdministrator,TradeOfficeController")]
public class InventoryController : Controller
{
    private readonly ApplicationDbContext _db;
    private readonly IStationScopeService _stationScope;
    private readonly IAuditService _audit;
    private readonly UserManager<ApplicationUser> _userManager;

    public InventoryController(ApplicationDbContext db, IStationScopeService stationScope, IAuditService audit, UserManager<ApplicationUser> userManager)
    {
        _db = db;
        _stationScope = stationScope;
        _audit = audit;
        _userManager = userManager;
    }

    // GET: /Inventory — tank balances with opening stock, received/sold today, monthly
    // consumption, and low/critical stock flags (auto-calculated, not manually maintained).
    public async Task<IActionResult> Index()
    {
        var visibleStationIds = await _stationScope.GetVisibleStationIdsAsync(User);

        var tanksQuery = _db.Tanks.Include(t => t.Station).Include(t => t.FuelType).AsQueryable();
        if (visibleStationIds is not null) tanksQuery = tanksQuery.Where(t => visibleStationIds.Contains(t.StationId));
        var tanks = await tanksQuery.ToListAsync();

        var todayStart = DateTime.UtcNow.Date;
        var monthStart = new DateTime(todayStart.Year, todayStart.Month, 1, 0, 0, 0, DateTimeKind.Utc);

        var rows = new List<TankBalanceRow>();
        foreach (var tank in tanks)
        {
            var receivedToday = await _db.FuelPurchases
                .Where(p => p.TankId == tank.Id && p.DeliveryDate >= todayStart)
                .SumAsync(p => (decimal?)p.QuantityDelivered) ?? 0;

            var soldToday = await _db.FuelTransactions
                .Where(t => t.Pump!.TankId == tank.Id && t.TransactionDate >= todayStart)
                .SumAsync(t => (decimal?)t.Quantity) ?? 0;

            var soldThisMonth = await _db.FuelTransactions
                .Where(t => t.Pump!.TankId == tank.Id && t.TransactionDate >= monthStart)
                .SumAsync(t => (decimal?)t.Quantity) ?? 0;

            rows.Add(new TankBalanceRow
            {
                TankId = tank.Id,
                TankCode = tank.TankCode,
                FuelTypeName = tank.FuelType?.Name ?? "-",
                StationName = tank.Station?.Name ?? "-",
                Capacity = tank.Capacity,
                CurrentLevel = tank.CurrentLevel,
                OpeningStockToday = tank.CurrentLevel - receivedToday + soldToday, // back-calculated
                ReceivedToday = receivedToday,
                SoldToday = soldToday,
                SoldThisMonth = soldThisMonth,
                IsLowStock = tank.CurrentLevel <= tank.LowStockThreshold,
                IsCriticalStock = tank.CurrentLevel <= tank.LowStockThreshold / 2
            });
        }

        return View(rows);
    }

    // GET: /Inventory/Deliveries — full delivery history.
    public async Task<IActionResult> Deliveries()
    {
        var visibleStationIds = await _stationScope.GetVisibleStationIdsAsync(User);

        var query = _db.FuelPurchases.Include(p => p.Tank).ThenInclude(t => t!.Station)
            .Include(p => p.Tank).ThenInclude(t => t!.FuelType)
            .OrderByDescending(p => p.DeliveryDate).AsQueryable();

        if (visibleStationIds is not null) query = query.Where(p => visibleStationIds.Contains(p.Tank!.StationId));

        return View(await query.Take(200).ToListAsync());
    }

    // GET: /Inventory/RecordDelivery — only the Trade Office Controller records deliveries.
    [Authorize(Roles = "TradeOfficeController")]
    public async Task<IActionResult> RecordDelivery()
    {
        var visibleStationIds = await _stationScope.GetVisibleStationIdsAsync(User);

        var tanksQuery = _db.Tanks.Include(t => t.Station).Include(t => t.FuelType).AsQueryable();
        if (visibleStationIds is not null) tanksQuery = tanksQuery.Where(t => visibleStationIds.Contains(t.StationId));
        var tanks = await tanksQuery.ToListAsync();

        return View(new RecordDeliveryViewModel
        {
            Tanks = tanks.Select(t => new TankOption(t.Id, $"{t.Station?.Name} — {t.TankCode} ({t.FuelType?.Name})")).ToList()
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "TradeOfficeController")]
    public async Task<IActionResult> RecordDelivery(RecordDeliveryViewModel model)
    {
        var tank = await _db.Tanks.FindAsync(model.TankId);
        if (tank is null)
        {
            ModelState.AddModelError(string.Empty, "Select a valid tank.");
        }
        else if (!await _stationScope.CanAccessStationAsync(User, tank.StationId))
        {
            return Forbid();
        }

        if (!ModelState.IsValid || tank is null)
        {
            var visibleStationIds = await _stationScope.GetVisibleStationIdsAsync(User);
            var tanksQuery = _db.Tanks.Include(t => t.Station).Include(t => t.FuelType).AsQueryable();
            if (visibleStationIds is not null) tanksQuery = tanksQuery.Where(t => visibleStationIds.Contains(t.StationId));
            model.Tanks = (await tanksQuery.ToListAsync())
                .Select(t => new TankOption(t.Id, $"{t.Station?.Name} — {t.TankCode} ({t.FuelType?.Name})")).ToList();
            return View(model);
        }

        var previousLevel = tank.CurrentLevel;
        if (model.QuantityDelivered <= 0 || model.CostPerUnit < 0 || previousLevel + model.QuantityDelivered > tank.Capacity)
        {
            ModelState.AddModelError(nameof(model.QuantityDelivered), "Delivery quantity must be positive and must not exceed the tank's remaining capacity.");
            var scoped = await _stationScope.GetVisibleStationIdsAsync(User);
            var tanks = _db.Tanks.Include(t => t.Station).Include(t => t.FuelType).AsQueryable();
            if (scoped is not null) tanks = tanks.Where(t => scoped.Contains(t.StationId));
            model.Tanks = (await tanks.ToListAsync()).Select(t => new TankOption(t.Id, $"{t.Station?.Name} — {t.TankCode} ({t.FuelType?.Name})")).ToList();
            return View(model);
        }
        var newLevel = previousLevel + model.QuantityDelivered;

        var userId = _userManager.GetUserId(User)!;

        await using var tx = await _db.Database.BeginTransactionAsync();
        _db.FuelPurchases.Add(new FuelPurchase
        {
            TankId = tank.Id,
            QuantityDelivered = model.QuantityDelivered,
            CostPerUnit = model.CostPerUnit,
            SupplierName = model.SupplierName,
            PreviousTankLevel = previousLevel,
            NewTankLevel = newLevel,
            DeliveryReferenceNumber = model.DeliveryReferenceNumber,
            Remarks = model.Remarks,
            DeliveryDate = DateTime.UtcNow,
            RecordedByUserId = userId
        });

        tank.CurrentLevel = newLevel;

        await _db.SaveChangesAsync();

        await _audit.LogAsync(userId, "FuelPurchase.Record",
            $"Tank {tank.TankCode}: +{model.QuantityDelivered} ({previousLevel} -> {newLevel}), supplier {model.SupplierName}, reference {model.DeliveryReferenceNumber}");
        await tx.CommitAsync();

        TempData["Success"] = $"Delivery recorded. Tank {tank.TankCode} now at {newLevel}.";
        return RedirectToAction(nameof(Index));
    }
}
