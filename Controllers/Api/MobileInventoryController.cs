using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services;
using GasStationSystem.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace GasStationSystem.Controllers.Api;

/// <summary>
/// Underground tank balances and delivery records. Mirrors InventoryController:
/// Super Admin and Trade Office inspectors can read; only Trade Office records deliveries.
/// </summary>
[Route("api/mobile")]
[Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.SuperAdministrator + "," + Roles.TradeOfficeController)]
public class MobileInventoryController : MobileApiBaseController
{
    private readonly INotificationService _notifications;

    public MobileInventoryController(ApplicationDbContext db, IStationScopeService stationScope, IAuditService audit,
        UserManager<ApplicationUser> users, INotificationService notifications) : base(db, stationScope, audit, users)
    {
        _notifications = notifications;
    }

    public sealed record DeliveryRequest(int TankId, decimal QuantityDelivered, decimal CostPerUnit,
        string? SupplierName, string? DeliveryReferenceNumber, string? Remarks, string? ClientRequestId);

    [HttpGet("tanks")]
    public async Task<IActionResult> Tanks([FromQuery] int? stationId)
    {
        var visible = await VisibleStationIdsAsync();
        var query = Db.Tanks.AsNoTracking().Include(t => t.Station).Include(t => t.FuelType).AsQueryable();
        if (visible is not null) query = query.Where(t => visible.Contains(t.StationId));
        if (stationId is > 0)
        {
            if (!await CanAccessStationAsync(stationId.Value)) return Forbidden();
            query = query.Where(t => t.StationId == stationId.Value);
        }
        var tanks = await query.OrderBy(t => t.Station!.Name).ThenBy(t => t.TankCode).ToListAsync();

        var todayStart = DateTime.UtcNow.Date;
        var monthStart = new DateTime(todayStart.Year, todayStart.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var ids = tanks.Select(t => t.Id).ToList();
        var received = await Db.FuelPurchases.Where(p => ids.Contains(p.TankId) && p.DeliveryDate >= todayStart)
            .GroupBy(p => p.TankId).Select(g => new { g.Key, Total = g.Sum(p => p.QuantityDelivered) }).ToDictionaryAsync(x => x.Key, x => x.Total);
        var soldToday = await Db.FuelTransactions.Where(t => t.Pump != null && ids.Contains(t.Pump.TankId) && t.TransactionDate >= todayStart)
            .GroupBy(t => t.Pump!.TankId).Select(g => new { g.Key, Total = g.Sum(t => t.Quantity) }).ToDictionaryAsync(x => x.Key, x => x.Total);
        var soldMonth = await Db.FuelTransactions.Where(t => t.Pump != null && ids.Contains(t.Pump.TankId) && t.TransactionDate >= monthStart)
            .GroupBy(t => t.Pump!.TankId).Select(g => new { g.Key, Total = g.Sum(t => t.Quantity) }).ToDictionaryAsync(x => x.Key, x => x.Total);

        return Ok(tanks.Select(t =>
        {
            var receivedToday = received.GetValueOrDefault(t.Id);
            var sold = soldToday.GetValueOrDefault(t.Id);
            return new
            {
                t.Id,
                t.TankCode,
                t.StationId,
                stationName = t.Station?.Name,
                t.FuelTypeId,
                fuelTypeName = t.FuelType?.Name,
                t.Capacity,
                t.CurrentLevel,
                t.LowStockThreshold,
                fillPercent = t.Capacity <= 0 ? 0 : Math.Round(t.CurrentLevel / t.Capacity * 100m, 1),
                openingStockToday = t.CurrentLevel - receivedToday + sold,
                receivedToday,
                soldToday = sold,
                soldThisMonth = soldMonth.GetValueOrDefault(t.Id),
                isLowStock = t.CurrentLevel <= t.LowStockThreshold,
                isCriticalStock = t.CurrentLevel <= t.LowStockThreshold / 2
            };
        }));
    }

    [HttpGet("tanks/{id:int}")]
    public async Task<IActionResult> Tank(int id, [FromQuery] int? take)
    {
        var tank = await Db.Tanks.AsNoTracking().Include(t => t.Station).Include(t => t.FuelType).FirstOrDefaultAsync(t => t.Id == id);
        if (tank is null) return NotFound();
        if (!await CanAccessStationAsync(tank.StationId)) return Forbidden();
        var deliveries = await Db.FuelPurchases.AsNoTracking().Where(p => p.TankId == id)
            .OrderByDescending(p => p.DeliveryDate).Take(PageSize(take, 20, 100))
            .Select(p => new { p.Id, p.QuantityDelivered, p.CostPerUnit, p.SupplierName, p.PreviousTankLevel, p.NewTankLevel, p.DeliveryReferenceNumber, p.Remarks, p.DeliveryDate, p.RecordedByUserId })
            .ToListAsync();
        return Ok(new
        {
            tank.Id, tank.TankCode, tank.StationId, stationName = tank.Station?.Name,
            tank.FuelTypeId, fuelTypeName = tank.FuelType?.Name, tank.Capacity, tank.CurrentLevel,
            tank.LowStockThreshold, isLowStock = tank.CurrentLevel <= tank.LowStockThreshold,
            deliveries
        });
    }

    [HttpGet("deliveries")]
    public async Task<IActionResult> Deliveries([FromQuery] int? stationId, [FromQuery] int? tankId, [FromQuery] int? take)
    {
        var visible = await VisibleStationIdsAsync();
        var query = Db.FuelPurchases.AsNoTracking()
            .Include(p => p.Tank).ThenInclude(t => t!.Station)
            .Include(p => p.Tank).ThenInclude(t => t!.FuelType)
            .AsQueryable();
        if (visible is not null) query = query.Where(p => visible.Contains(p.Tank!.StationId));
        if (stationId is > 0)
        {
            if (!await CanAccessStationAsync(stationId.Value)) return Forbidden();
            query = query.Where(p => p.Tank!.StationId == stationId.Value);
        }
        if (tankId is > 0) query = query.Where(p => p.TankId == tankId.Value);
        var rows = await query.OrderByDescending(p => p.DeliveryDate).Take(PageSize(take, 100, 500)).ToListAsync();
        return Ok(rows.Select(p => new
        {
            p.Id, p.TankId, tankCode = p.Tank?.TankCode, stationId = p.Tank?.StationId, stationName = p.Tank?.Station?.Name,
            fuelTypeName = p.Tank?.FuelType?.Name, p.QuantityDelivered, p.CostPerUnit, p.SupplierName,
            p.PreviousTankLevel, p.NewTankLevel, p.DeliveryReferenceNumber, p.Remarks, p.DeliveryDate, p.RecordedByUserId
        }));
    }

    [HttpPost("deliveries")]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.TradeOfficeController)]
    public async Task<IActionResult> RecordDelivery([FromBody] DeliveryRequest body)
    {
        var tank = await Db.Tanks.Include(t => t.Station).Include(t => t.FuelType).FirstOrDefaultAsync(t => t.Id == body.TankId);
        if (tank is null) return BadRequestError("Select a valid tank.");
        if (!await CanAccessStationAsync(tank.StationId)) return Forbidden();
        if (body.QuantityDelivered <= 0 || body.CostPerUnit < 0)
            return BadRequestError("Delivery quantity must be positive and the unit cost cannot be negative.");
        if (tank.CurrentLevel + body.QuantityDelivered > tank.Capacity)
            return BadRequestError($"Delivery quantity must not exceed the tank's remaining capacity ({tank.Capacity - tank.CurrentLevel:0.##} L).");
        if (body.QuantityDelivered > 1_000_000m) return BadRequestError("Delivery quantity is unreasonably large.");

        var clientRequestId = string.IsNullOrWhiteSpace(body.ClientRequestId) ? null : body.ClientRequestId.Trim();
        if (clientRequestId is { Length: > 64 }) return BadRequestError("The client request id is too long.");
        if (clientRequestId is not null)
        {
            var existing = await Db.FuelPurchases.AsNoTracking().FirstOrDefaultAsync(p => p.ClientRequestId == clientRequestId);
            if (existing is not null) return Ok(await DeliveryPayloadAsync(existing.Id, duplicate: true));
        }

        var previousLevel = tank.CurrentLevel;
        var newLevel = previousLevel + body.QuantityDelivered;
        var purchase = new FuelPurchase
        {
            TankId = tank.Id,
            QuantityDelivered = body.QuantityDelivered,
            CostPerUnit = body.CostPerUnit,
            SupplierName = body.SupplierName?.Trim(),
            PreviousTankLevel = previousLevel,
            NewTankLevel = newLevel,
            DeliveryReferenceNumber = body.DeliveryReferenceNumber?.Trim(),
            Remarks = body.Remarks?.Trim(),
            DeliveryDate = DateTime.UtcNow,
            RecordedByUserId = CurrentUserId,
            ClientRequestId = clientRequestId
        };
        try
        {
            await using var tx = await Db.Database.BeginTransactionAsync();
            Db.FuelPurchases.Add(purchase);
            tank.CurrentLevel = newLevel;
            await Db.SaveChangesAsync();
            await Audit.LogAsync(CurrentUserId, "FuelPurchase.Record",
                $"Tank {tank.TankCode}: +{body.QuantityDelivered} ({previousLevel} -> {newLevel}), supplier {body.SupplierName}, reference {body.DeliveryReferenceNumber} (mobile).");
            await tx.CommitAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } && clientRequestId is not null)
        {
            Db.ChangeTracker.Clear();
            var winner = await Db.FuelPurchases.AsNoTracking().FirstOrDefaultAsync(p => p.ClientRequestId == clientRequestId);
            if (winner is not null) return Ok(await DeliveryPayloadAsync(winner.Id, duplicate: true));
            return ConflictError("This delivery was already recorded.");
        }

        await _notifications.SendAsync(NotificationType.FuelDeliveryAlert,
            $"Delivery of {body.QuantityDelivered:0.##} L recorded for tank {tank.TankCode} at {tank.Station?.Name}. Tank level is now {newLevel:0.##} L.",
            targetRoles: new[] { Roles.SuperAdministrator, Roles.TradeOfficeController });
        return Ok(await DeliveryPayloadAsync(purchase.Id, duplicate: false));
    }

    private async Task<object?> DeliveryPayloadAsync(int id, bool duplicate)
    {
        var p = await Db.FuelPurchases.AsNoTracking()
            .Include(x => x.Tank).ThenInclude(t => t!.Station)
            .Include(x => x.Tank).ThenInclude(t => t!.FuelType)
            .FirstOrDefaultAsync(x => x.Id == id);
        if (p is null) return null;
        var tank = await Db.Tanks.AsNoTracking().FirstOrDefaultAsync(t => t.Id == p.TankId);
        return new
        {
            duplicate,
            delivery = new
            {
                p.Id, p.TankId, tankCode = p.Tank?.TankCode, stationId = p.Tank?.StationId, stationName = p.Tank?.Station?.Name,
                fuelTypeName = p.Tank?.FuelType?.Name, p.QuantityDelivered, p.CostPerUnit, p.SupplierName,
                p.PreviousTankLevel, p.NewTankLevel, p.DeliveryReferenceNumber, p.Remarks, p.DeliveryDate, p.RecordedByUserId
            },
            tankLevel = tank?.CurrentLevel,
            tankCapacity = tank?.Capacity
        };
    }
}
