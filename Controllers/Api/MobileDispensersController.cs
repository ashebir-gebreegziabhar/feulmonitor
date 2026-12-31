using System.ComponentModel.DataAnnotations;
using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services;
using GasStationSystem.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GasStationSystem.Controllers.Api;

public sealed class MobileDispenserRequest
{
    [Range(1, int.MaxValue)] public int StationId { get; set; }
    [Range(1, int.MaxValue)] public int TankId { get; set; }
    [Required, StringLength(50)] public string Code { get; set; } = string.Empty;
    public bool IsOperational { get; set; } = true;
}

// "Dispenser" is the user-facing name for the Pump entity; the database table is unchanged.
[Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme)]
[Route("api/mobile/dispensers")]
public sealed class MobileDispensersController : MobileApiBaseController
{
    public MobileDispensersController(ApplicationDbContext db, IStationScopeService scope, IAuditService audit,
        UserManager<ApplicationUser> users) : base(db, scope, audit, users)
    {
    }

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] int? stationId)
    {
        var visible = await VisibleStationIdsAsync();
        var query = Db.Pumps.AsNoTracking().Include(p => p.Tank).ThenInclude(t => t!.FuelType).Include(p => p.Station).AsQueryable();
        if (visible is not null) query = query.Where(p => visible.Contains(p.StationId));
        var resolved = await ResolveStationFilterAsync(stationId);
        if (resolved is null) return Forbidden();
        if (resolved > 0) query = query.Where(p => p.StationId == resolved);

        var dispensers = await query.OrderBy(p => p.StationId).ThenBy(p => p.PumpCode).Select(p => new
        {
            p.Id, p.StationId, stationName = p.Station!.Name, code = p.PumpCode, p.IsOperational,
            p.TankId, tankCode = p.Tank!.TankCode, fuelTypeId = p.Tank!.FuelTypeId,
            fuelType = p.Tank.FuelType!.Name, tankLevel = p.Tank.CurrentLevel, tankCapacity = p.Tank.Capacity
        }).ToListAsync();

        var ids = dispensers.Select(d => d.Id).ToList();
        var usage = await Db.FuelTransactions.AsNoTracking().Where(t => ids.Contains(t.PumpId))
            .GroupBy(t => t.PumpId)
            .Select(g => new
            {
                PumpId = g.Key, Count = g.Count(), Volume = g.Sum(t => t.Quantity),
                LastUsedAt = g.Max(t => t.TransactionDate)
            }).ToListAsync();

        return Ok(dispensers.Select(d => new
        {
            d.Id, d.StationId, d.stationName, d.code, d.IsOperational, d.TankId, d.tankCode,
            d.fuelTypeId, d.fuelType, d.tankLevel, d.tankCapacity,
            transactionCount = usage.FirstOrDefault(u => u.PumpId == d.Id)?.Count ?? 0,
            totalVolume = usage.FirstOrDefault(u => u.PumpId == d.Id)?.Volume ?? 0m,
            lastUsedAtUtc = usage.FirstOrDefault(u => u.PumpId == d.Id)?.LastUsedAt
        }));
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Details(int id)
    {
        var dispenser = await Db.Pumps.AsNoTracking().Include(p => p.Tank).ThenInclude(t => t!.FuelType).Include(p => p.Station)
            .SingleOrDefaultAsync(p => p.Id == id);
        if (dispenser is null) return NotFound();
        if (!await CanAccessStationAsync(dispenser.StationId)) return Forbidden();
        var history = await Db.FuelTransactions.AsNoTracking().Where(t => t.PumpId == id)
            .OrderByDescending(t => t.TransactionDate).Take(20)
            .Select(t => new { t.Id, t.ReceiptNumber, t.TransactionDate, t.Quantity, t.UnitPrice, plate = t.Vehicle!.PlateNumber, fuelType = t.FuelType!.Name, t.PaymentStatus })
            .ToListAsync();
        return Ok(new
        {
            dispenser.Id, dispenser.StationId, stationName = dispenser.Station?.Name, code = dispenser.PumpCode,
            dispenser.IsOperational, dispenser.TankId, tankCode = dispenser.Tank?.TankCode,
            fuelTypeId = dispenser.Tank?.FuelTypeId, fuelType = dispenser.Tank?.FuelType?.Name,
            tankLevel = dispenser.Tank?.CurrentLevel, tankCapacity = dispenser.Tank?.Capacity, history
        });
    }

    [HttpPost]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.SuperAdministrator + "," + Roles.StationManager)]
    public async Task<IActionResult> Create([FromBody] MobileDispenserRequest request)
    {
        if (!await CanAccessStationAsync(request.StationId)) return Forbidden();
        var tank = await Db.Tanks.SingleOrDefaultAsync(t => t.Id == request.TankId && t.StationId == request.StationId);
        if (tank is null) return BadRequestError("Select a tank that belongs to the chosen station.");
        if (await Db.Pumps.AnyAsync(p => p.StationId == request.StationId && p.PumpCode == request.Code.Trim()))
            return ConflictError("That dispenser code already exists at this station.");
        var pump = new Pump
        {
            StationId = request.StationId, TankId = tank.Id, PumpCode = request.Code.Trim(), IsOperational = request.IsOperational
        };
        Db.Pumps.Add(pump);
        await Db.SaveChangesAsync();
        await WriteAuditAsync("Mobile.Dispenser.Create", $"Dispenser {pump.PumpCode} created at station #{pump.StationId}; tank {tank.TankCode}.");
        return Created($"/api/mobile/dispensers/{pump.Id}", new { pump.Id, code = pump.PumpCode, pump.IsOperational, pump.TankId });
    }

    [HttpPut("{id:int}")]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.SuperAdministrator + "," + Roles.StationManager)]
    public async Task<IActionResult> Update(int id, [FromBody] MobileDispenserRequest request)
    {
        var pump = await Db.Pumps.FindAsync(id);
        if (pump is null) return NotFound();
        if (!await CanAccessStationAsync(pump.StationId)) return Forbidden();
        if (pump.StationId != request.StationId) return BadRequestError("A dispenser cannot be moved to another station.");
        var tank = await Db.Tanks.SingleOrDefaultAsync(t => t.Id == request.TankId && t.StationId == pump.StationId);
        if (tank is null) return BadRequestError("Select a tank that belongs to this station.");
        if (await Db.Pumps.AnyAsync(p => p.Id != id && p.StationId == pump.StationId && p.PumpCode == request.Code.Trim()))
            return ConflictError("That dispenser code already exists at this station.");
        pump.PumpCode = request.Code.Trim();
        pump.TankId = tank.Id;
        pump.IsOperational = request.IsOperational;
        await Db.SaveChangesAsync();
        await WriteAuditAsync("Mobile.Dispenser.Update", $"Dispenser #{id} updated; code={pump.PumpCode}; operational={pump.IsOperational}.");
        return Ok(new { pump.Id, code = pump.PumpCode, pump.IsOperational, pump.TankId });
    }

    [HttpPost("{id:int}/toggle")]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.SuperAdministrator + "," + Roles.StationManager)]
    public async Task<IActionResult> Toggle(int id)
    {
        var pump = await Db.Pumps.FindAsync(id);
        if (pump is null) return NotFound();
        if (!await CanAccessStationAsync(pump.StationId)) return Forbidden();
        pump.IsOperational = !pump.IsOperational;
        await Db.SaveChangesAsync();
        await WriteAuditAsync("Mobile.Dispenser.Toggle", $"Dispenser {pump.PumpCode} operational={pump.IsOperational}.");
        return Ok(new { pump.Id, pump.IsOperational });
    }

    [HttpDelete("{id:int}")]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.SuperAdministrator)]
    public async Task<IActionResult> Delete(int id)
    {
        var pump = await Db.Pumps.FindAsync(id);
        if (pump is null) return NotFound();
        if (await Db.FuelTransactions.AnyAsync(t => t.PumpId == id))
            return ConflictError("This dispenser has dispensing history and cannot be deleted. Mark it not operational instead.");
        Db.Pumps.Remove(pump);
        await Db.SaveChangesAsync();
        await WriteAuditAsync("Mobile.Dispenser.Delete", $"Dispenser {pump.PumpCode} (#{id}) deleted.");
        return NoContent();
    }
}
