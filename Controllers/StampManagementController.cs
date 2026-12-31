using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services.Interfaces;
using GasStationSystem.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GasStationSystem.Controllers;

[Authorize]
public class StampManagementController : Controller
{
    private readonly ApplicationDbContext _db;
    private readonly IAuditService _audit;
    private readonly UserManager<ApplicationUser> _users;
    private readonly IWebHostEnvironment _env;
    private static readonly Dictionary<string, string> Mimes = new(StringComparer.OrdinalIgnoreCase)
    { [".png"] = "image/png", [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg", [".webp"] = "image/webp" };

    public StampManagementController(ApplicationDbContext db, IAuditService audit, UserManager<ApplicationUser> users, IWebHostEnvironment env)
    { _db = db; _audit = audit; _users = users; _env = env; }

    [HttpGet, Authorize(Roles = "SuperAdministrator,StationManager")]
    public async Task<IActionResult> Index()
    {
        var ids = await GetManagedStationIds();
        var stations = await _db.Stations.Where(s => ids.Contains(s.Id)).OrderBy(s => s.Name).ToListAsync();
        ViewBag.Stamps = await _db.DocumentStamps.Where(s => s.StationId != null && ids.Contains(s.StationId.Value) && !s.IsTradeOfficeStamp).ToDictionaryAsync(s => s.StationId!.Value);
        return View(stations);
    }

    [HttpGet, Authorize(Roles = "SuperAdministrator,StationManager")]
    public async Task<IActionResult> Station(int stationId)
    {
        if (!await CanManageStation(stationId)) return Forbid();
        var station = await _db.Stations.FindAsync(stationId);
        if (station is null) return NotFound();
        var stamp = await _db.DocumentStamps.FirstOrDefaultAsync(s => s.StationId == stationId && !s.IsTradeOfficeStamp)
            ?? new DocumentStamp { StationId = stationId, WidthPx = 140, LeftPercent = 70, TopPercent = 70 };
        ViewBag.Station = station;
        return View("Edit", await BuildViewModel(stamp, station, new[] { "Invoice", "OverrideRequest" }));
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = "SuperAdministrator,StationManager")]
    public async Task<IActionResult> SaveStation(int stationId, IFormFile? stampImage, int widthPx, int leftPercent, int topPercent,
        bool isActive, bool includeOnOverrideRequests, List<StampLayoutInput> layouts)
    {
        if (!await CanManageStation(stationId)) return Forbid();
        var stamp = await _db.DocumentStamps.FirstOrDefaultAsync(s => s.StationId == stationId && !s.IsTradeOfficeStamp)
            ?? new DocumentStamp { StationId = stationId };
        if (stampImage is { Length: > 0 })
        {
            var url = await StoreImage(stampImage);
            if (url is null) { TempData["Error"] = "Stamp upload must be PNG, JPEG or WebP and no larger than 5 MB."; return RedirectToAction(nameof(Station), new { stationId }); }
            stamp.ImageUrl = url;
        }
        if (string.IsNullOrWhiteSpace(stamp.ImageUrl)) { TempData["Error"] = "Upload a station stamp before saving."; return RedirectToAction(nameof(Station), new { stationId }); }
        if (widthPx is < 40 or > 500 || leftPercent is < 0 or > 100 || topPercent is < 0 or > 100 || !ValidateLayouts(layouts, new[] { "Invoice", "OverrideRequest" })) return BadRequest("Invalid stamp or layout settings.");
        stamp.WidthPx = widthPx; stamp.LeftPercent = leftPercent; stamp.TopPercent = topPercent;
        stamp.IsActive = isActive; stamp.IncludeOnOverrideRequests = includeOnOverrideRequests;
        stamp.UpdatedAt = DateTime.UtcNow; stamp.UpdatedByUserId = _users.GetUserId(User)!;
        await using var tx = await _db.Database.BeginTransactionAsync();
        if (_db.Entry(stamp).State == EntityState.Detached) _db.DocumentStamps.Add(stamp);
        await _db.SaveChangesAsync();
        await SaveLayouts(stamp.Id, layouts);
        await tx.CommitAsync();
        await _audit.LogAsync(stamp.UpdatedByUserId, "StationStamp.Update", $"Station #{stationId}; stamp {stamp.ImageUrl}; layouts {layouts.Count}; active={isActive}");
        TempData["Success"] = "Station stamp and A4/A5 document layouts saved.";
        return RedirectToAction(nameof(Station), new { stationId });
    }

    [HttpGet, Authorize(Roles = "SuperAdministrator,TradeOfficeController")]
    public async Task<IActionResult> TradeOffice()
    {
        var stamp = await _db.DocumentStamps.FirstOrDefaultAsync(s => s.IsTradeOfficeStamp)
            ?? new DocumentStamp { IsTradeOfficeStamp = true, WidthPx = 170, LeftPercent = 72, TopPercent = 65 };
        return View(await BuildViewModel(stamp, null, new[] { "TradeOfficeResponse" }));
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = "SuperAdministrator,TradeOfficeController")]
    public async Task<IActionResult> SaveTradeOffice(IFormFile? stampImage, int widthPx, int leftPercent, int topPercent,
        bool isActive, List<StampLayoutInput> layouts)
    {
        var stamp = await _db.DocumentStamps.FirstOrDefaultAsync(s => s.IsTradeOfficeStamp)
            ?? new DocumentStamp { IsTradeOfficeStamp = true };
        if (stampImage is { Length: > 0 })
        {
            var url = await StoreImage(stampImage);
            if (url is null) { TempData["Error"] = "Stamp upload must be PNG, JPEG or WebP and no larger than 5 MB."; return RedirectToAction(nameof(TradeOffice)); }
            stamp.ImageUrl = url;
        }
        if (string.IsNullOrWhiteSpace(stamp.ImageUrl)) { TempData["Error"] = "Upload a Trade Office stamp before saving."; return RedirectToAction(nameof(TradeOffice)); }
        if (widthPx is < 40 or > 500 || leftPercent is < 0 or > 100 || topPercent is < 0 or > 100 || !ValidateLayouts(layouts, new[] { "TradeOfficeResponse" })) return BadRequest("Invalid stamp or layout settings.");
        stamp.IsTradeOfficeStamp = true; stamp.StationId = null; stamp.WidthPx = widthPx; stamp.LeftPercent = leftPercent; stamp.TopPercent = topPercent;
        stamp.IsActive = isActive; stamp.UpdatedAt = DateTime.UtcNow; stamp.UpdatedByUserId = _users.GetUserId(User)!;
        await using var tx = await _db.Database.BeginTransactionAsync();
        if (_db.Entry(stamp).State == EntityState.Detached) _db.DocumentStamps.Add(stamp);
        await _db.SaveChangesAsync();
        await SaveLayouts(stamp.Id, layouts);
        await tx.CommitAsync();
        await _audit.LogAsync(stamp.UpdatedByUserId, "TradeOfficeStamp.Update", $"Stamp {stamp.ImageUrl}; response layouts {layouts.Count}; active={isActive}");
        TempData["Success"] = "Trade Office stamp and A4/A5 response layouts saved.";
        return RedirectToAction(nameof(TradeOffice));
    }

    private async Task<StampManagementViewModel> BuildViewModel(DocumentStamp stamp, Station? station, string[] documentTypes)
    {
        var layouts = stamp.Id == 0 ? new List<StampDocumentLayout>() : await _db.StampDocumentLayouts.Where(l => l.DocumentStampId == stamp.Id).ToListAsync();
        var result = new StampManagementViewModel { Stamp = stamp, Station = station };
        foreach (var type in documentTypes)
        foreach (var paper in new[] { "A4", "A5" })
        {
            var existing = layouts.FirstOrDefault(l => l.DocumentType == type && l.PaperSize == paper);
            result.Layouts.Add(existing is null
                ? new StampLayoutInput { DocumentType = type, PaperSize = paper, Placement = "Bottom", Alignment = "Center" }
                : new StampLayoutInput { DocumentType = type, PaperSize = paper, Placement = existing.Placement, Alignment = "Center", WidthMm = existing.WidthMm, HeightMm = existing.HeightMm, SpacingMm = existing.SpacingMm, MarginTopMm = existing.MarginTopMm, MarginBottomMm = existing.MarginBottomMm, MarginLeftMm = existing.MarginLeftMm, MarginRightMm = existing.MarginRightMm });
        }
        return result;
    }

    private static bool ValidateLayouts(List<StampLayoutInput>? layouts, string[] types)
    {
        if (layouts is null || layouts.Count != types.Length * 2) return false;
        var expected = types.SelectMany(t => new[] { (t, "A4"), (t, "A5") }).ToHashSet();
        return layouts.All(l => expected.Contains((l.DocumentType, l.PaperSize))
            && (l.Placement is "Top" or "Bottom" or "Both")
            && l.Alignment == "Center"
            && l.WidthMm >= 10 && l.HeightMm >= 8
            && l.SpacingMm is >= 0 and <= 30
            && l.MarginTopMm is >= 0 and <= 30 && l.MarginBottomMm is >= 0 and <= 30
            && l.MarginLeftMm is >= 0 and <= 30 && l.MarginRightMm is >= 0 and <= 30
            && l.WidthMm + l.MarginLeftMm + l.MarginRightMm <= (l.PaperSize == "A4" ? 186 : 124)
            && l.HeightMm <= (l.PaperSize == "A4" ? 120 : 60)
            && (l.Placement == "Both"
                ? 2 * l.HeightMm + l.MarginTopMm + l.MarginBottomMm + 2 * l.SpacingMm <= (l.PaperSize == "A4" ? 273 : 186)
                : l.HeightMm + l.MarginTopMm + l.MarginBottomMm + l.SpacingMm <= (l.PaperSize == "A4" ? 273 : 186)))
            && layouts.Select(l => (l.DocumentType, l.PaperSize)).Distinct().Count() == layouts.Count;
    }

    private async Task SaveLayouts(int stampId, List<StampLayoutInput> inputs)
    {
        foreach (var input in inputs)
        {
            var row = await _db.StampDocumentLayouts.FirstOrDefaultAsync(l => l.DocumentStampId == stampId && l.DocumentType == input.DocumentType && l.PaperSize == input.PaperSize);
            if (row is null) { row = new StampDocumentLayout { DocumentStampId = stampId, DocumentType = input.DocumentType, PaperSize = input.PaperSize }; _db.StampDocumentLayouts.Add(row); }
            row.Placement = input.Placement; row.Alignment = "Center"; row.WidthMm = input.WidthMm; row.HeightMm = input.HeightMm; row.SpacingMm = input.SpacingMm;
            row.MarginTopMm = input.MarginTopMm; row.MarginBottomMm = input.MarginBottomMm; row.MarginLeftMm = input.MarginLeftMm; row.MarginRightMm = input.MarginRightMm;
        }
        await _db.SaveChangesAsync();
    }

    private async Task<List<int>> GetManagedStationIds()
    {
        if (User.IsInRole(Roles.SuperAdministrator)) return await _db.Stations.Select(s => s.Id).ToListAsync();
        var uid = _users.GetUserId(User)!;
        var ids = await _db.AdminStationAssignments.Where(a => a.UserId == uid).Select(a => a.StationId).ToListAsync();
        var user = await _users.FindByIdAsync(uid);
        if (user?.StationId is int primary) ids.Add(primary);
        return ids.Distinct().ToList();
    }

    private async Task<bool> CanManageStation(int stationId) => (await GetManagedStationIds()).Contains(stationId);

    private async Task<string?> StoreImage(IFormFile file)
    {
        if (file.Length is <= 0 or > 5 * 1024 * 1024) return null;
        var extension = Path.GetExtension(file.FileName);
        if (!Mimes.TryGetValue(extension, out var mime) || !string.Equals(file.ContentType, mime, StringComparison.OrdinalIgnoreCase)) return null;
        await using var input = file.OpenReadStream(); using var memory = new MemoryStream(); await input.CopyToAsync(memory); var bytes = memory.ToArray();
        if (!HasSignature(extension, bytes)) return null;
        var directory = Path.Combine(_env.WebRootPath, "uploads", "stamps"); Directory.CreateDirectory(directory);
        var name = $"stamp-{Guid.NewGuid():N}{extension.ToLowerInvariant()}";
        await System.IO.File.WriteAllBytesAsync(Path.Combine(directory, name), bytes);
        return $"/uploads/stamps/{name}";
    }

    private static bool HasSignature(string extension, byte[] bytes) => extension.ToLowerInvariant() switch
    {
        ".png" => bytes.Length >= 8 && bytes[0] == 137 && bytes[1] == 80 && bytes[2] == 78 && bytes[3] == 71,
        ".jpg" or ".jpeg" => bytes.Length >= 3 && bytes[0] == 255 && bytes[1] == 216 && bytes[2] == 255,
        ".webp" => bytes.Length >= 12 && System.Text.Encoding.ASCII.GetString(bytes, 0, 4) == "RIFF" && System.Text.Encoding.ASCII.GetString(bytes, 8, 4) == "WEBP",
        _ => false
    };
}
