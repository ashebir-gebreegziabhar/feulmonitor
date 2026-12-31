using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using System.Text;

namespace GasStationSystem.Controllers;

// Station Operator and Trade Office reads/edits are constrained to assigned stations; Super Admin sees all.
[Authorize(Roles = "SuperAdministrator,TradeOfficeController,Operator")]
public class StationsController : Controller
{
    private readonly ApplicationDbContext _db;
    private readonly IStationScopeService _stationScope;
    private readonly IConfiguration _configuration;
    private readonly IWebHostEnvironment _environment;
    private readonly IAuditService _audit;
    private readonly UserManager<ApplicationUser> _users;
    private static readonly Dictionary<string, string> StampTypes = new(StringComparer.OrdinalIgnoreCase)
    { [".png"] = "image/png", [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg", [".webp"] = "image/webp" };

    public StationsController(ApplicationDbContext db, IStationScopeService stationScope, IConfiguration configuration,
        IWebHostEnvironment environment, IAuditService audit, UserManager<ApplicationUser> users)
    {
        _db = db; _stationScope = stationScope; _configuration = configuration; _environment = environment; _audit = audit; _users = users;
    }

    private bool StationStampRequired => _configuration.GetValue<bool?>("StampSettings:RequireStationStampOnRegistration") ?? true;

    // Shared by every action that renders a map — a missing key means the view falls
    // back to a friendly "configure GoogleMaps:ApiKey" message instead of a broken map.
    private void SetGoogleMapsApiKey() => ViewBag.GoogleMapsApiKey = _configuration["GoogleMaps:ApiKey"];

    public async Task<IActionResult> Index()
    {
        var visibleStationIds = await _stationScope.GetVisibleStationIdsAsync(User);

        var query = _db.Stations.Include(s => s.Pumps).Include(s => s.Tanks).AsQueryable();
        if (visibleStationIds is not null) query = query.Where(s => visibleStationIds.Contains(s.Id));

        return View(await query.ToListAsync());
    }

    // GET: /Stations/Map — fleet-wide overview for operational monitoring: every visible
    // station plotted on one map, so dispatch/ops staff can see the whole network at once.
    public async Task<IActionResult> Map()
    {
        SetGoogleMapsApiKey();

        var visibleStationIds = await _stationScope.GetVisibleStationIdsAsync(User);
        var query = _db.Stations.Where(s => s.Latitude != null && s.Longitude != null).AsQueryable();
        if (visibleStationIds is not null) query = query.Where(s => visibleStationIds.Contains(s.Id));

        var stationsWithCoordinates = await query.ToListAsync();
        var stationsMissingCoordinates = visibleStationIds is null
            ? await _db.Stations.CountAsync(s => s.Latitude == null || s.Longitude == null)
            : await _db.Stations.CountAsync(s => visibleStationIds.Contains(s.Id) && (s.Latitude == null || s.Longitude == null));

        ViewBag.StationsMissingCoordinates = stationsMissingCoordinates;
        return View(stationsWithCoordinates);
    }

    // Super Admin or Trade Office may register stations; the creator is assigned station-scoped visibility.
    [Authorize(Roles = "SuperAdministrator,TradeOfficeController")]
    public IActionResult Create()
    {
        SetGoogleMapsApiKey();
        ViewBag.StationStampRequired = StationStampRequired;
        return View(new Station());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "SuperAdministrator,TradeOfficeController")]
    public async Task<IActionResult> Create(Station station, IFormFile? stampImage)
    {
        if (StationStampRequired && stampImage is not { Length: > 0 } && !User.IsInRole(Roles.TradeOfficeController)) ModelState.AddModelError("stampImage", "An official station stamp is required by system configuration.");
        if (stampImage is { Length: > 0 } && !User.IsInRole(Roles.SuperAdministrator)) return Forbid();
        if (stampImage is { Length: > 0 } && !IsValidStamp(stampImage)) ModelState.AddModelError("stampImage", "Upload a valid PNG, JPEG, or WebP image no larger than 5 MB.");
        if (!ModelState.IsValid)
        {
            SetGoogleMapsApiKey(); ViewBag.StationStampRequired = StationStampRequired;
            return View(station);
        }

        await using var tx = await _db.Database.BeginTransactionAsync();
        _db.Stations.Add(station);
        await _db.SaveChangesAsync();
        if (User.IsInRole(Roles.TradeOfficeController))
        {
            var creatorId = _users.GetUserId(User)!;
            _db.AdminStationAssignments.Add(new AdminStationAssignment { UserId = creatorId, StationId = station.Id, AssignedByUserId = creatorId });
            await _db.SaveChangesAsync();
        }
        if (stampImage is { Length: > 0 })
        {
            var url = await StoreStampAsync(stampImage);
            if (url is null) { await tx.RollbackAsync(); ModelState.AddModelError("stampImage", "The uploaded image could not be validated."); SetGoogleMapsApiKey(); ViewBag.StationStampRequired = StationStampRequired; return View(station); }
            await CreateStationStampAsync(station.Id, url);
        }
        await tx.CommitAsync();
        await _audit.LogAsync(_users.GetUserId(User)!, "Station.Create", $"Station #{station.Id} '{station.Name}' created.");
        TempData["Success"] = $"Station '{station.Name}' created.";
        return RedirectToAction(nameof(Details), new { id = station.Id });
    }

    public async Task<IActionResult> Details(int id)
    {
        if (!await _stationScope.CanAccessStationAsync(User, id)) return Forbid();
        SetGoogleMapsApiKey();

        var station = await _db.Stations
            .Include(s => s.Pumps).ThenInclude(p => p.Tank)
            .Include(s => s.Tanks).ThenInclude(t => t.FuelType)
            .FirstOrDefaultAsync(s => s.Id == id);

        if (station is null) return NotFound();

        ViewBag.FuelTypes = await _db.FuelTypes.ToListAsync();
        return View(station);
    }

    [HttpPost, Authorize(Roles = "SuperAdministrator")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddTank(int stationId, int fuelTypeId, string tankCode, decimal capacity)
    {
        if (!await _stationScope.CanAccessStationAsync(User, stationId)) return Forbid();

        _db.Tanks.Add(new Tank
        {
            StationId = stationId,
            FuelTypeId = fuelTypeId,
            TankCode = tankCode,
            Capacity = capacity,
            CurrentLevel = 0
        });
        await _db.SaveChangesAsync();
        return RedirectToAction(nameof(Details), new { id = stationId });
    }

    [HttpPost, Authorize(Roles = "SuperAdministrator")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddDespensor(int stationId, int tankId, string despensorCode)
    {
        if (!await _stationScope.CanAccessStationAsync(User, stationId)) return Forbid();

        _db.Pumps.Add(new Pump
        {
            StationId = stationId,
            TankId = tankId,
            PumpCode = despensorCode,
            IsOperational = true
        });
        await _db.SaveChangesAsync();
        return RedirectToAction(nameof(Details), new { id = stationId });
    }

    // GET: /Stations/Edit/5 — Super Admin edits full station info; a Station Administrator
    // may adjust their own station's contact/location details but not re-scope it.
    [Authorize(Roles = "SuperAdministrator,TradeOfficeController")]
    public async Task<IActionResult> Edit(int id)
    {
        if (!await _stationScope.CanAccessStationAsync(User, id)) return Forbid();
        SetGoogleMapsApiKey();

        var station = await _db.Stations.FindAsync(id);
        if (station is null) return NotFound();
        ViewBag.StationStamp = await _db.DocumentStamps.FirstOrDefaultAsync(s => s.StationId == id && !s.IsTradeOfficeStamp);
        return View(station);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "SuperAdministrator,TradeOfficeController")]
    public async Task<IActionResult> Edit(int id, Station station, IFormFile? stampImage)
    {
        if (id != station.Id) return BadRequest();
        if (!await _stationScope.CanAccessStationAsync(User, id)) return Forbid();
        if (stampImage is { Length: > 0 } && !User.IsInRole(Roles.SuperAdministrator)) return Forbid();
        if (stampImage is { Length: > 0 } && !IsValidStamp(stampImage)) ModelState.AddModelError("stampImage", "Upload a valid PNG, JPEG, or WebP image no larger than 5 MB.");
        if (!ModelState.IsValid)
        {
            SetGoogleMapsApiKey(); ViewBag.StationStamp = await _db.DocumentStamps.FirstOrDefaultAsync(s => s.StationId == id && !s.IsTradeOfficeStamp);
            return View(station);
        }

        var existing = await _db.Stations.FirstOrDefaultAsync(s => s.Id == id);
        if (existing is null) return NotFound();
        existing.Name = station.Name; existing.StationCode = station.StationCode; existing.Region = station.Region;
        existing.City = station.City; existing.Address = station.Address; existing.Phone = station.Phone; existing.Email = station.Email;
        existing.Latitude = station.Latitude; existing.Longitude = station.Longitude; existing.TaxRatePercent = station.TaxRatePercent;
        if (stampImage is { Length: > 0 })
        {
            if (!User.IsInRole(Roles.SuperAdministrator) && !await _stationScope.CanAccessStationAsync(User, id)) return Forbid();
            var url = await StoreStampAsync(stampImage);
            if (url is null) return BadRequest("Invalid stamp image.");
            var stamp = await _db.DocumentStamps.FirstOrDefaultAsync(s => s.StationId == id && !s.IsTradeOfficeStamp);
            if (stamp is null) await CreateStationStampAsync(id, url, "StationStamp.Replace");
            else { var oldUrl = stamp.ImageUrl; stamp.ImageUrl = url; stamp.IsActive = true; stamp.UpdatedAt = DateTime.UtcNow; stamp.UpdatedByUserId = _users.GetUserId(User)!; await _db.SaveChangesAsync(); await _audit.LogAsync(_users.GetUserId(User)!, "StationStamp.Replace", $"Station #{id}; replaced {oldUrl} with {url}."); }
        }
        await _db.SaveChangesAsync();
        TempData["Success"] = "Station updated.";
        return RedirectToAction(nameof(Details), new { id });
    }

    // Only Super Admin may activate, deactivate, assign, or delete stations.
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "SuperAdministrator")]
    public async Task<IActionResult> ToggleActive(int id)
    {
        var station = await _db.Stations.FindAsync(id);
        if (station is null) return NotFound();

        station.IsActive = !station.IsActive;
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Station {(station.IsActive ? "activated" : "deactivated")}.";
        return RedirectToAction(nameof(Index));
    }

    // Delete is only permitted when the station has no operational data on record —
    // this preserves referential integrity and the audit trail for every real transaction.
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "SuperAdministrator")]
    public async Task<IActionResult> Delete(int id)
    {
        var station = await _db.Stations.FindAsync(id);
        if (station is null) return NotFound();

        var hasOperationalData = await _db.FuelTransactions.AnyAsync(t => t.StationId == id)
            || await _db.FuelPurchases.AnyAsync(p => p.Tank!.StationId == id)
            || await _db.StationFuelPrices.AnyAsync(p => p.StationId == id);

        if (hasOperationalData)
        {
            TempData["Error"] = "This station has operational data on record (sales, deliveries, or price history) and cannot be deleted. Deactivate it instead.";
            return RedirectToAction(nameof(Index));
        }

        _db.Stations.Remove(station);
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Station '{station.Name}' deleted.";
        return RedirectToAction(nameof(Index));
    }

    // GET: /Stations/AssignAdministrator/5 — Super Admin assigns a Station Administrator.
    [Authorize(Roles = "SuperAdministrator")]
    public async Task<IActionResult> AssignAdministrator(int id)
    {
        var station = await _db.Stations.Include(s => s.Manager).FirstOrDefaultAsync(s => s.Id == id);
        if (station is null) return NotFound();

        var stationAdmins = await _db.Users
            .Where(u => _db.UserRoles.Any(ur => ur.UserId == u.Id &&
                _db.Roles.Any(r => r.Id == ur.RoleId && r.Name == Roles.Operator)))
            .ToListAsync();

        ViewBag.StationAdmins = stationAdmins;
        return View(station);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "SuperAdministrator")]
    public async Task<IActionResult> AssignAdministrator(int id, string? managerUserId)
    {
        var station = await _db.Stations.FindAsync(id);
        if (station is null) return NotFound();

        station.ManagerUserId = string.IsNullOrWhiteSpace(managerUserId) ? null : managerUserId;

        if (!string.IsNullOrWhiteSpace(managerUserId))
        {
            var user = await _db.Users.FindAsync(managerUserId);
            if (user is not null) user.StationId = id; // ties their data-isolation scope to this station too
        }

        await _db.SaveChangesAsync();

        TempData["Success"] = "Station administrator assignment updated.";
        return RedirectToAction(nameof(Details), new { id });
    }
    private bool IsValidStamp(IFormFile file)
    {
        if (file.Length is <= 0 or > 5 * 1024 * 1024) return false;
        var ext = Path.GetExtension(file.FileName);
        if (!StampTypes.TryGetValue(ext, out var mime) || !string.Equals(file.ContentType, mime, StringComparison.OrdinalIgnoreCase)) return false;
        using var stream = file.OpenReadStream(); var bytes = new byte[12]; var count = stream.Read(bytes, 0, bytes.Length);
        return ext.ToLowerInvariant() switch
        {
            ".png" => count >= 8 && bytes[0] == 137 && bytes[1] == 80 && bytes[2] == 78 && bytes[3] == 71,
            ".jpg" or ".jpeg" => count >= 3 && bytes[0] == 255 && bytes[1] == 216 && bytes[2] == 255,
            ".webp" => count >= 12 && Encoding.ASCII.GetString(bytes, 0, 4) == "RIFF" && Encoding.ASCII.GetString(bytes, 8, 4) == "WEBP",
            _ => false
        };
    }

    private async Task<string?> StoreStampAsync(IFormFile file)
    {
        if (!IsValidStamp(file)) return null;
        var folder = Path.Combine(_environment.WebRootPath, "uploads", "stamps"); Directory.CreateDirectory(folder);
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant(); var name = $"station-{Guid.NewGuid():N}{ext}";
        await using var output = System.IO.File.Create(Path.Combine(folder, name)); await file.CopyToAsync(output);
        return $"/uploads/stamps/{name}";
    }

    private async Task CreateStationStampAsync(int stationId, string url, string auditAction = "StationStamp.Register")
    {
        var stamp = new DocumentStamp { StationId = stationId, IsTradeOfficeStamp = false, ImageUrl = url, IsActive = true,
            IncludeOnOverrideRequests = true, WidthPx = 140, LeftPercent = 70, TopPercent = 70,
            UpdatedAt = DateTime.UtcNow, UpdatedByUserId = _users.GetUserId(User)! };
        _db.DocumentStamps.Add(stamp); await _db.SaveChangesAsync();
        foreach (var type in new[] { "Invoice", "OverrideRequest" })
        foreach (var paper in new[] { "A4", "A5" })
            _db.StampDocumentLayouts.Add(new StampDocumentLayout { DocumentStampId = stamp.Id, DocumentType = type, PaperSize = paper,
                Placement = "Bottom", Alignment = "Right", WidthMm = paper == "A4" ? 38 : 30, HeightMm = paper == "A4" ? 22 : 18,
                MarginTopMm = 2, MarginBottomMm = 2, MarginLeftMm = 2, MarginRightMm = 2 });
        await _db.SaveChangesAsync();
        await _audit.LogAsync(_users.GetUserId(User)!, auditAction, $"Station #{stationId}; stamp {url}.");
    }

}
