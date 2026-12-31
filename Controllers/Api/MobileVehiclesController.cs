using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services;
using GasStationSystem.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VehicleEntity = GasStationSystem.Models.Vehicle;

namespace GasStationSystem.Controllers.Api;

public sealed class MobileVehicleRegisterRequest
{
    [Required, StringLength(20)] public string PlateNumber { get; set; } = string.Empty;
    [Required, StringLength(150)] public string OwnerName { get; set; } = string.Empty;
    [StringLength(150)] public string? Organization { get; set; }
    [StringLength(100)] public string? VehicleType { get; set; }
    [Range(1, int.MaxValue)] public int FuelTypeId { get; set; }
    [Range(1, int.MaxValue)] public int VehicleCategoryId { get; set; }
    [Range(typeof(decimal), "0.01", "9999999999999999.99", ErrorMessage = VehicleEntity.MaximumFuelLimitValidationMessage)] public decimal MaximumFuelLimit { get; set; }
    [Range(1, 8760)] public int? CustomRestrictionDurationHours { get; set; }
    [StringLength(32)] public string? FaydaNumber { get; set; }
    [StringLength(500)] public string? Remarks { get; set; }
    public int? StationId { get; set; }
}

public sealed class MobileVehicleUpdateRequest
{
    [Required, StringLength(20)] public string PlateNumber { get; set; } = string.Empty;
    [Required, StringLength(150)] public string OwnerName { get; set; } = string.Empty;
    [StringLength(150)] public string? Organization { get; set; }
    [StringLength(100)] public string? VehicleType { get; set; }
    [Range(1, int.MaxValue)] public int FuelTypeId { get; set; }
    [Range(1, int.MaxValue)] public int VehicleCategoryId { get; set; }
    [Range(typeof(decimal), "0.01", "9999999999999999.99", ErrorMessage = VehicleEntity.MaximumFuelLimitValidationMessage)] public decimal MaximumFuelLimit { get; set; }
    [Range(1, 8760)] public int? CustomRestrictionDurationHours { get; set; }
    [StringLength(32)] public string? FaydaNumber { get; set; }
    [StringLength(500)] public string? Remarks { get; set; }
    public string? Status { get; set; }
}

public sealed class MobileVehicleStatusRequest
{
    [Required] public string Status { get; set; } = nameof(VehicleStatus.Active);
}

[Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme)]
[Route("api/mobile/vehicles")]
public sealed class MobileVehiclesController : MobileApiBaseController
{
    private readonly IVehicleManagementService _vehicleManagement;
    private readonly IDataProtector _nationalIdProtector;

    public MobileVehiclesController(ApplicationDbContext db, IStationScopeService scope, IAuditService audit,
        UserManager<ApplicationUser> users, IVehicleManagementService vehicleManagement,
        IDataProtectionProvider protectionProvider) : base(db, scope, audit, users)
    {
        _vehicleManagement = vehicleManagement;
        _nationalIdProtector = protectionProvider.CreateProtector("GasStationSystem.Vehicle.FaydaNumber.v1");
    }

    [HttpGet]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Policy = "MobilePermission:" + MobilePermissionKeys.VehiclesView)]
    public async Task<IActionResult> List([FromQuery] string? q, [FromQuery] string? status, [FromQuery] bool? restricted,
        [FromQuery] int? categoryId, [FromQuery] int take = 100)
    {
        var query = Db.Vehicles.AsNoTracking().Include(v => v.FuelType).Include(v => v.VehicleCategory).AsQueryable();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim();
            query = query.Where(v => v.PlateNumber.Contains(term) || v.OwnerName.Contains(term) || (v.Organization != null && v.Organization.Contains(term)));
        }
        if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<VehicleStatus>(status, true, out var parsedStatus))
            query = query.Where(v => v.Status == parsedStatus);
        if (categoryId.HasValue) query = query.Where(v => v.VehicleCategoryId == categoryId);
        var vehicles = await query.OrderBy(v => v.PlateNumber).Take(PageSize(take, 100, 1000)).ToListAsync();
        var ids = vehicles.Select(v => v.Id).ToList();

        var latest = await Db.FuelTransactions.AsNoTracking()
            .Where(t => ids.Contains(t.VehicleId))
            .Where(t => !Db.FuelTransactions.Any(t2 => t2.VehicleId == t.VehicleId && t2.TransactionDate > t.TransactionDate))
            .ToListAsync();
        var latestByVehicle = latest.GroupBy(t => t.VehicleId).ToDictionary(g => g.Key, g => g.First());
        var activeOverrides = await Db.OverrideRequests.AsNoTracking()
            .Where(r => ids.Contains(r.VehicleId) && r.Status == OverrideStatus.Approved && r.ConsumedAt == null)
            .Select(r => r.VehicleId).Distinct().ToListAsync();
        var pendingOverrides = await Db.OverrideRequests.AsNoTracking()
            .Where(r => ids.Contains(r.VehicleId) && r.Status == OverrideStatus.Pending)
            .Select(r => r.VehicleId).Distinct().ToListAsync();

        var rows = vehicles.Select(v => BuildVehicleRow(v, latestByVehicle.GetValueOrDefault(v.Id), activeOverrides.Contains(v.Id), pendingOverrides.Contains(v.Id))).ToList();
        if (restricted.HasValue) rows = rows.Where(r => r.IsRestricted == restricted.Value).ToList();
        return Ok(new { count = rows.Count, vehicles = rows });
    }

    [HttpGet("{id:int}")]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Policy = "MobilePermission:" + MobilePermissionKeys.VehiclesView)]
    public async Task<IActionResult> Details(int id)
    {
        var vehicle = await Db.Vehicles.AsNoTracking().Include(v => v.FuelType).Include(v => v.VehicleCategory)
            .Include(v => v.Drivers).SingleOrDefaultAsync(v => v.Id == id);
        if (vehicle is null) return NotFound();
        var last = await Db.FuelTransactions.AsNoTracking().Where(t => t.VehicleId == id)
            .OrderByDescending(t => t.TransactionDate).FirstOrDefaultAsync();
        var activeOverride = await Db.OverrideRequests.AsNoTracking()
            .Where(r => r.VehicleId == id && r.Status == OverrideStatus.Approved && r.ConsumedAt == null)
            .OrderByDescending(r => r.ReviewedAt).FirstOrDefaultAsync();
        var pendingOverride = await Db.OverrideRequests.AsNoTracking()
            .Where(r => r.VehicleId == id && r.Status == OverrideStatus.Pending).OrderByDescending(r => r.RequestedAt).FirstOrDefaultAsync();
        var history = await Db.FuelTransactions.AsNoTracking().Where(t => t.VehicleId == id)
            .OrderByDescending(t => t.TransactionDate).Take(10)
            .Select(t => new { t.Id, t.ReceiptNumber, t.TransactionDate, t.Quantity, t.UnitPrice, t.ServiceChargeAmount, t.TaxAmount, station = t.Station!.Name, fuelType = t.FuelType!.Name, dispenser = t.Pump!.PumpCode })
            .ToListAsync();
        var stationName = vehicle.RegisteredAtStationId.HasValue
            ? await Db.Stations.Where(s => s.Id == vehicle.RegisteredAtStationId.Value).Select(s => s.Name).SingleOrDefaultAsync()
            : null;
        var row = BuildVehicleRow(vehicle, last, activeOverride is not null, pendingOverride is not null);

        string? fayda = null;
        if (IsSuperAdmin && !string.IsNullOrWhiteSpace(vehicle.FaydaNumberProtected))
            fayda = TryUnprotect(vehicle.FaydaNumberProtected);

        return Ok(new
        {
            vehicle = row, faydaNumber = fayda,
            registeredStation = stationName,
            pendingOverride = pendingOverride is null ? null : new { pendingOverride.Id, pendingOverride.RequestReferenceNumber, pendingOverride.RequestedAt, pendingOverride.RequestedQuantity },
            history, drivers = vehicle.Drivers.Select(d => new { d.Id, d.FullName, d.LicenseNumber, d.Phone })
        });
    }

    [HttpGet("lookup")]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.SuperAdministrator + "," + Roles.StationManager)]
    public async Task<IActionResult> LookupByNationalId([FromQuery] string nationalId)
    {
        nationalId = (nationalId ?? string.Empty).Trim();
        if (nationalId.Length is < 8 or > 32 || !Regex.IsMatch(nationalId, "^[A-Za-z0-9-]+$"))
            return BadRequestError("Enter a valid Fayda/National ID (8–32 letters, digits, or hyphens).");

        var candidates = await Db.Vehicles.AsNoTracking().Include(v => v.FuelType).Include(v => v.VehicleCategory)
            .Where(v => v.FaydaNumberProtected != null).ToListAsync();
        var scope = IsSuperAdmin ? null : await VisibleStationIdsAsync();
        List<int>? scopedVehicleIds = null;
        if (scope is not null) scopedVehicleIds = await VehiclesVisibleAtStationsAsync(scope);

        var matches = new List<object>();
        foreach (var vehicle in candidates)
        {
            if (TryUnprotect(vehicle.FaydaNumberProtected) != nationalId) continue;
            if (scopedVehicleIds is not null && !scopedVehicleIds.Contains(vehicle.Id)
                && !(vehicle.RegisteredAtStationId.HasValue && scope!.Contains(vehicle.RegisteredAtStationId.Value))) continue;
            matches.Add(new
            {
                vehicle.Id, vehicle.PlateNumber, vehicle.OwnerName, vehicle.Organization, vehicle.MaximumFuelLimit,
                vehicle.Status, vehicle.IsRestricted, vehicle.RestrictionEndsAt, fuelType = vehicle.FuelType?.Name,
                category = vehicle.VehicleCategory?.Name
            });
        }
        await WriteAuditAsync("Mobile.Vehicle.SearchNationalId", $"National ID lookup returned {matches.Count} match(es); value not logged.");
        return Ok(new { count = matches.Count, vehicles = matches });
    }

    [HttpGet("restriction-plans")]
    public async Task<IActionResult> RestrictionPlans() => Ok(new
    {
        standardHours = new[] { 24, 48, 72, 168, 360 },
        categories = await Db.VehicleCategories.OrderBy(c => c.Name)
            .Select(c => new { c.Id, c.Name, c.RestrictionDurationHours, c.IsActive }).ToListAsync()
    });

    [HttpPost]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Policy = "MobilePermission:" + MobilePermissionKeys.VehiclesRegister)]
    public async Task<IActionResult> Register([FromBody] MobileVehicleRegisterRequest request)
    {
        var plate = request.PlateNumber.Trim().ToUpperInvariant();
        if (await Db.Vehicles.AnyAsync(v => v.PlateNumber.ToUpper() == plate)) return ConflictError("That vehicle is already registered.");
        if (request.MaximumFuelLimit < 0.01m) return BadRequestError(VehicleEntity.MaximumFuelLimitValidationMessage);
        var category = await Db.VehicleCategories.SingleOrDefaultAsync(c => c.Id == request.VehicleCategoryId && c.IsActive);
        if (category is null) return BadRequestError("Select an active vehicle category.");
        if (!await Db.FuelTypes.AnyAsync(f => f.Id == request.FuelTypeId)) return BadRequestError("Select a valid fuel type.");
        if (!string.IsNullOrWhiteSpace(request.FaydaNumber) && !IsValidFayda(request.FaydaNumber))
            return BadRequestError("Enter a valid Fayda/National ID (8–32 letters, digits, or hyphens).");
        var fayda = NullIfBlank(request.FaydaNumber);

        var user = await LoadCurrentUserAsync();
        int? stationId;
        if (IsStationRole || (!IsSuperAdmin && !IsAuditor && !IsTradeOffice))
        {
            stationId = user?.StationId ?? 0;
            if (stationId is 0) return BadRequestError("Your account has no active station assignment.");
        }
        else if (request.StationId.HasValue)
        {
            if (!await CanAccessStationAsync(request.StationId.Value)) return Forbidden();
            stationId = request.StationId;
        }
        else stationId = user?.StationId;

        var vehicle = new VehicleEntity
        {
            PlateNumber = plate,
            OwnerName = request.OwnerName.Trim(),
            Organization = NullIfBlank(request.Organization),
            VehicleType = NullIfBlank(request.VehicleType),
            FuelTypeId = request.FuelTypeId,
            VehicleCategoryId = category.Id,
            RegisteredAtStationId = stationId is > 0 ? stationId : null,
            MaximumFuelLimit = request.MaximumFuelLimit,
            CustomRestrictionDurationHours = request.CustomRestrictionDurationHours,
            FaydaNumberProtected = fayda is null ? null : _nationalIdProtector.Protect(fayda),
            Remarks = NullIfBlank(request.Remarks),
            CreatedAt = DateTime.UtcNow,
            Status = VehicleStatus.Active
        };
        try { await _vehicleManagement.RegisterAsync(vehicle, User); }
        catch (UnauthorizedAccessException) { return Forbidden(); }
        catch (ArgumentOutOfRangeException ex) { return BadRequestError(ex.Message); }
        await WriteAuditAsync("Mobile.Vehicle.Register",
            $"Plate {vehicle.PlateNumber}; station #{vehicle.RegisteredAtStationId}; maximum={vehicle.MaximumFuelLimit}; plan={vehicle.CustomRestrictionDurationHours?.ToString() ?? "category"}; Fayda recorded: {vehicle.FaydaNumberProtected is not null}.");
        return Created($"/api/mobile/vehicles/{vehicle.Id}", new { vehicle.Id, vehicle.PlateNumber, vehicle.MaximumFuelLimit, vehicle.RegisteredAtStationId });
    }

    [HttpPut("{id:int}")]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.SuperAdministrator)]
    public async Task<IActionResult> Update(int id, [FromBody] MobileVehicleUpdateRequest request)
    {
        var vehicle = await Db.Vehicles.FindAsync(id);
        if (vehicle is null) return NotFound();
        var plate = request.PlateNumber.Trim().ToUpperInvariant();
        if (await Db.Vehicles.AnyAsync(v => v.Id != id && v.PlateNumber.ToUpper() == plate)) return ConflictError("That plate number belongs to another vehicle.");
        var category = await Db.VehicleCategories.SingleOrDefaultAsync(c => c.Id == request.VehicleCategoryId && c.IsActive);
        if (category is null) return BadRequestError("Select an active vehicle category.");
        if (!await Db.FuelTypes.AnyAsync(f => f.Id == request.FuelTypeId)) return BadRequestError("Select a valid fuel type.");
        if (!string.IsNullOrWhiteSpace(request.Status) && !Enum.TryParse<VehicleStatus>(request.Status, true, out _))
            return BadRequestError("Status must be Active, Disabled, or Blacklisted.");
        if (!string.IsNullOrWhiteSpace(request.FaydaNumber) && !IsValidFayda(request.FaydaNumber))
            return BadRequestError("Enter a valid Fayda/National ID (8–32 letters, digits, or hyphens).");
        var fayda = NullIfBlank(request.FaydaNumber);

        vehicle.PlateNumber = plate;
        vehicle.OwnerName = request.OwnerName.Trim();
        vehicle.Organization = NullIfBlank(request.Organization);
        vehicle.VehicleType = NullIfBlank(request.VehicleType);
        vehicle.FuelTypeId = request.FuelTypeId;
        vehicle.VehicleCategoryId = category.Id;
        vehicle.MaximumFuelLimit = request.MaximumFuelLimit;
        vehicle.CustomRestrictionDurationHours = request.CustomRestrictionDurationHours;
        vehicle.Remarks = NullIfBlank(request.Remarks);
        if (request.FaydaNumber is not null)
            vehicle.FaydaNumberProtected = fayda is null ? null : _nationalIdProtector.Protect(fayda);
        if (!string.IsNullOrWhiteSpace(request.Status) && Enum.TryParse<VehicleStatus>(request.Status, true, out var status))
            vehicle.Status = status;
        try { await _vehicleManagement.UpdateAsync(vehicle, User); }
        catch (UnauthorizedAccessException) { return Forbidden(); }
        catch (ArgumentOutOfRangeException ex) { return BadRequestError(ex.Message); }
        await WriteAuditAsync("Mobile.Vehicle.Update", $"Vehicle #{id} ({vehicle.PlateNumber}) updated; status={vehicle.Status}; plan={vehicle.CustomRestrictionDurationHours?.ToString() ?? "category"}.");
        return Ok(new { vehicle.Id, vehicle.PlateNumber, vehicle.Status, vehicle.MaximumFuelLimit });
    }

    [HttpPost("{id:int}/status")]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.SuperAdministrator)]
    public async Task<IActionResult> SetStatus(int id, [FromBody] MobileVehicleStatusRequest request)
    {
        if (!Enum.TryParse<VehicleStatus>(request.Status, true, out var status))
            return BadRequestError("Status must be Active, Disabled, or Blacklisted.");
        var vehicle = await Db.Vehicles.FindAsync(id);
        if (vehicle is null) return NotFound();
        vehicle.Status = status;
        try { await _vehicleManagement.UpdateAsync(vehicle, User); }
        catch (UnauthorizedAccessException) { return Forbidden(); }
        await WriteAuditAsync("Mobile.Vehicle.Status", $"Vehicle {vehicle.PlateNumber} status={vehicle.Status}.");
        return Ok(new { vehicle.Id, vehicle.Status });
    }

    [HttpDelete("{id:int}")]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.SuperAdministrator)]
    public async Task<IActionResult> Delete(int id)
    {
        var vehicle = await Db.Vehicles.FindAsync(id);
        if (vehicle is null) return NotFound();
        if (await Db.FuelTransactions.AnyAsync(t => t.VehicleId == id) || await Db.OverrideRequests.AnyAsync(r => r.VehicleId == id))
            return ConflictError("This vehicle has transaction or override history and cannot be deleted. Disable it instead.");
        if (await Db.BlockedRefillAttempts.AnyAsync(b => b.VehicleId == id))
            return ConflictError("This vehicle has blocked refill attempts on record and cannot be deleted. Disable it instead.");
        Db.Vehicles.Remove(vehicle);
        await Db.SaveChangesAsync();
        await WriteAuditAsync("Mobile.Vehicle.Delete", $"Vehicle {vehicle.PlateNumber} (#{id}) deleted.");
        return NoContent();
    }

    private sealed record VehicleRow(
        int Id, string PlateNumber, string OwnerName, string? Organization, string? VehicleType,
        int FuelTypeId, string? FuelType, int? VehicleCategoryId, string? Category,
        decimal MaximumFuelLimit, string Status, string EligibilityStatus,
        DateTime? LastRefuelingAt, int RestrictionHours, DateTime? RestrictionStartedAt,
        DateTime? RestrictionEndsAt, DateTime? NextEligibleAtUtc, int RemainingMinutes,
        bool IsRestricted, bool HasPendingOverride);

    private VehicleRow BuildVehicleRow(VehicleEntity v, FuelTransaction? last, bool hasActiveOverride, bool hasPendingOverride)
    {
        var hours = v.CustomRestrictionDurationHours ?? v.VehicleCategory?.RestrictionDurationHours ?? 72;
        var restrictionEnd = last?.RestrictionEndsAt ?? v.RestrictionEndsAt ?? last?.TransactionDate.AddHours(hours);
        var now = DateTime.UtcNow;
        var isRestricted = v.Status == VehicleStatus.Active && restrictionEnd.HasValue && restrictionEnd.Value > now
                           && !hasActiveOverride;
        string state;
        if (v.Status != VehicleStatus.Active) state = v.Status.ToString();
        else if (hasPendingOverride) state = "Authorization Pending";
        else if (hasActiveOverride) state = "Override Approved";
        else if (isRestricted) state = "Restricted";
        else state = "Eligible";
        return new VehicleRow(
            v.Id, v.PlateNumber, v.OwnerName, v.Organization, v.VehicleType, v.FuelTypeId, v.FuelType?.Name,
            v.VehicleCategoryId, v.VehicleCategory?.Name, v.MaximumFuelLimit, v.Status.ToString(), state,
            v.LastRefuelingAt, hours, last?.RestrictionStartedAt ?? v.RestrictionStartedAt, restrictionEnd,
            isRestricted ? restrictionEnd : null,
            isRestricted && restrictionEnd.HasValue ? (int)Math.Max(0, (restrictionEnd.Value - now).TotalMinutes) : 0,
            isRestricted, hasPendingOverride);
    }

    private static bool IsValidFayda(string value)
    {
        var trimmed = value.Trim();
        return trimmed.Length is >= 8 and <= 32 && Regex.IsMatch(trimmed, "^[A-Za-z0-9-]+$");
    }

    private string? TryUnprotect(string? protectedValue)
    {
        if (string.IsNullOrWhiteSpace(protectedValue)) return null;
        try { return _nationalIdProtector.Unprotect(protectedValue); }
        catch (CryptographicException) { return null; }
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
