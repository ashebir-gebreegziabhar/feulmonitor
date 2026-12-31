using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services.Interfaces;
using GasStationSystem.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GasStationSystem.Controllers;

// Feature 5: only the Super Admin customizes receipt templates system-wide;
// per-station overrides can also be set here (still Super Admin only — a Station
// Administrator can't alter what appears on their receipts beyond the assigned template).
[Authorize(Roles = "SuperAdministrator")]
public class SettingsController : Controller
{
    private readonly ApplicationDbContext _db;
    private readonly IReceiptSettingsService _receiptSettings;
    private readonly ILoginAppearanceService _loginAppearance;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IWebHostEnvironment _env;

    private static readonly string[] AllowedImageExtensions = { ".jpg", ".jpeg", ".png", ".webp" };
    private const long MaxUploadBytes = 8 * 1024 * 1024; // 8 MB

    public SettingsController(
        ApplicationDbContext db,
        IReceiptSettingsService receiptSettings,
        ILoginAppearanceService loginAppearance,
        UserManager<ApplicationUser> userManager,
        IWebHostEnvironment env)
    {
        _db = db;
        _receiptSettings = receiptSettings;
        _loginAppearance = loginAppearance;
        _userManager = userManager;
        _env = env;
    }

    // GET: /Settings/Receipt — edit the system-wide default template.
    [HttpGet]
    public async Task<IActionResult> Receipt()
    {
        var settings = await _receiptSettings.GetEffectiveSettingsAsync(null);
        ViewBag.Stations = await _db.Stations.ToListAsync();
        return View(settings);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Receipt(ReceiptSettings settings)
    {
        settings.StationId = null; // this form always edits the global default
        await _receiptSettings.SaveAsync(settings, _userManager.GetUserId(User)!);

        TempData["Success"] = "Default receipt template updated.";
        return RedirectToAction(nameof(Receipt));
    }

    // GET: /Settings/StationReceipt?stationId=1 — per-station override.
    [HttpGet]
    public async Task<IActionResult> StationReceipt(int stationId)
    {
        var station = await _db.Stations.FindAsync(stationId);
        if (station is null) return NotFound();

        var settings = await _db.ReceiptSettings.FirstOrDefaultAsync(r => r.StationId == stationId)
            ?? new ReceiptSettings { StationId = stationId, CompanyName = station.Name };

        ViewBag.StationName = station.Name;
        return View(settings);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> StationReceipt(ReceiptSettings settings)
    {
        await _receiptSettings.SaveAsync(settings, _userManager.GetUserId(User)!);

        TempData["Success"] = "Station receipt template updated.";
        return RedirectToAction(nameof(StationReceipt), new { stationId = settings.StationId });
    }

    // GET: /Settings/Appearance — customize the login page background/branding.
    [HttpGet]
    public async Task<IActionResult> Appearance()
    {
        var current = await _loginAppearance.GetAsync();
        return View(new LoginAppearanceViewModel
        {
            BackgroundImageUrl = current.BackgroundImageUrl,
            BrandTitle = current.BrandTitle,
            BrandSubtitle = current.BrandSubtitle
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Appearance(LoginAppearanceViewModel model)
    {
        var backgroundUrl = model.BackgroundImageUrl;

        if (model.BackgroundImageFile is { Length: > 0 } file)
        {
            var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (!AllowedImageExtensions.Contains(extension))
            {
                ModelState.AddModelError(nameof(model.BackgroundImageFile), "Only .jpg, .jpeg, .png, or .webp images are allowed.");
            }
            else if (file.Length > MaxUploadBytes)
            {
                ModelState.AddModelError(nameof(model.BackgroundImageFile), "Image must be 8 MB or smaller.");
            }
            else
            {
                var uploadsDir = Path.Combine(_env.WebRootPath, "uploads", "branding");
                Directory.CreateDirectory(uploadsDir);

                var fileName = $"login-bg-{Guid.NewGuid():N}{extension}";
                var fullPath = Path.Combine(uploadsDir, fileName);

                using (var stream = new FileStream(fullPath, FileMode.Create))
                {
                    await file.CopyToAsync(stream);
                }

                backgroundUrl = $"/uploads/branding/{fileName}";
            }
        }

        if (string.IsNullOrWhiteSpace(backgroundUrl))
        {
            ModelState.AddModelError(nameof(model.BackgroundImageUrl), "Provide an image URL or upload a file.");
        }

        if (!ModelState.IsValid)
        {
            model.BackgroundImageUrl = backgroundUrl ?? model.BackgroundImageUrl;
            return View(model);
        }

        await _loginAppearance.SaveAsync(backgroundUrl!, model.BrandTitle, model.BrandSubtitle, _userManager.GetUserId(User)!);

        TempData["Success"] = "Login page appearance updated.";
        return RedirectToAction(nameof(Appearance));
    }
}
