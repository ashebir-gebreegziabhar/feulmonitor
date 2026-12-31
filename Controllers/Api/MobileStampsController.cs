using System.Text;
using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services;
using GasStationSystem.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GasStationSystem.Controllers.Api;

[Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme)]
[Route("api/mobile/stamps")]
public sealed class MobileStampsController : MobileApiBaseController
{
    private static readonly Dictionary<string, string> AllowedTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".png"] = "image/png", [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg", [".webp"] = "image/webp"
    };

    private readonly IWebHostEnvironment _env;

    public MobileStampsController(ApplicationDbContext db, IStationScopeService scope, IAuditService audit,
        UserManager<ApplicationUser> users, IWebHostEnvironment env) : base(db, scope, audit, users)
    {
        _env = env;
    }

    [HttpGet]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.SuperAdministrator)]
    public async Task<IActionResult> All()
    {
        var stamps = await Db.DocumentStamps.AsNoTracking().Include(s => s.Station).OrderBy(s => s.Station != null).ThenBy(s => s.Station!.Name)
            .Select(s => new
            {
                s.Id, s.StationId, stationName = s.Station != null ? s.Station.Name : null, s.IsTradeOfficeStamp,
                s.ImageUrl, s.WidthPx, s.LeftPercent, s.TopPercent, s.IsActive, s.IncludeOnOverrideRequests, s.UpdatedAt
            }).ToListAsync();
        return Ok(stamps);
    }

    [HttpGet("trade-office")]
    public async Task<IActionResult> TradeOfficeStamp()
    {
        var stamp = await Db.DocumentStamps.AsNoTracking().FirstOrDefaultAsync(s => s.IsTradeOfficeStamp);
        return stamp is null ? NotFound(new { error = "No Trade Office stamp is configured." }) : Ok(stamp);
    }

    [HttpPost("station/{stationId:int}")]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.SuperAdministrator + "," + Roles.StationManager)]
    public async Task<IActionResult> UploadStationStamp(int stationId, IFormFile? file, [FromForm] int? widthPx, [FromForm] int? leftPercent, [FromForm] int? topPercent)
    {
        if (!await CanAccessStationAsync(stationId)) return Forbidden();
        if (file is null || !IsValidImage(file)) return BadRequestError("Upload a PNG, JPEG, or WebP image no larger than 5 MB.");
        var url = await StoreAsync(file);
        if (url is null) return BadRequestError("The uploaded image could not be validated.");
        var stamp = await Db.DocumentStamps.FirstOrDefaultAsync(s => s.StationId == stationId && !s.IsTradeOfficeStamp);
        if (stamp is null)
        {
            stamp = new DocumentStamp
            {
                StationId = stationId, IsTradeOfficeStamp = false, ImageUrl = url, IsActive = true,
                IncludeOnOverrideRequests = true, WidthPx = widthPx ?? 140, LeftPercent = leftPercent ?? 70, TopPercent = topPercent ?? 70,
                UpdatedAt = DateTime.UtcNow, UpdatedByUserId = CurrentUserId
            };
            Db.DocumentStamps.Add(stamp);
            await Db.SaveChangesAsync();
            foreach (var type in new[] { "Invoice", "OverrideRequest" })
            foreach (var paper in new[] { "A4", "A5" })
                Db.StampDocumentLayouts.Add(new StampDocumentLayout
                {
                    DocumentStampId = stamp.Id, DocumentType = type, PaperSize = paper,
                    Placement = "Bottom", Alignment = "Right",
                    WidthMm = paper == "A4" ? 38 : 30, HeightMm = paper == "A4" ? 22 : 18,
                    MarginTopMm = 2, MarginBottomMm = 2, MarginLeftMm = 2, MarginRightMm = 2
                });
            await Db.SaveChangesAsync();
        }
        else
        {
            stamp.ImageUrl = url;
            stamp.IsActive = true;
            stamp.WidthPx = widthPx ?? stamp.WidthPx;
            stamp.LeftPercent = leftPercent ?? stamp.LeftPercent;
            stamp.TopPercent = topPercent ?? stamp.TopPercent;
            stamp.UpdatedAt = DateTime.UtcNow;
            stamp.UpdatedByUserId = CurrentUserId;
            await Db.SaveChangesAsync();
        }
        await WriteAuditAsync("Mobile.StationStamp.Save", $"Station #{stationId}; stamp {url}.");
        return Ok(new { stamp.Id, stamp.StationId, stamp.ImageUrl, stamp.WidthPx, stamp.LeftPercent, stamp.TopPercent, stamp.IsActive });
    }

    [HttpPost("trade-office")]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.SuperAdministrator + "," + Roles.TradeOfficeController)]
    public async Task<IActionResult> UploadTradeOfficeStamp(IFormFile? file, [FromForm] int? widthPx, [FromForm] int? leftPercent, [FromForm] int? topPercent)
    {
        if (file is null || !IsValidImage(file)) return BadRequestError("Upload a PNG, JPEG, or WebP image no larger than 5 MB.");
        var url = await StoreAsync(file);
        if (url is null) return BadRequestError("The uploaded image could not be validated.");
        var stamp = await Db.DocumentStamps.FirstOrDefaultAsync(s => s.IsTradeOfficeStamp);
        if (stamp is null)
        {
            stamp = new DocumentStamp { IsTradeOfficeStamp = true, ImageUrl = url, IsActive = true, UpdatedAt = DateTime.UtcNow, UpdatedByUserId = CurrentUserId };
            Db.DocumentStamps.Add(stamp);
        }
        stamp.ImageUrl = url;
        stamp.IsActive = true;
        stamp.WidthPx = widthPx ?? stamp.WidthPx;
        stamp.LeftPercent = leftPercent ?? stamp.LeftPercent;
        stamp.TopPercent = topPercent ?? stamp.TopPercent;
        stamp.UpdatedAt = DateTime.UtcNow;
        stamp.UpdatedByUserId = CurrentUserId;
        await Db.SaveChangesAsync();
        await WriteAuditAsync("Mobile.TradeOfficeStamp.Save", $"Trade Office stamp updated: {url}.");
        return Ok(new { stamp.Id, stamp.ImageUrl, stamp.WidthPx, stamp.LeftPercent, stamp.TopPercent, stamp.IsActive });
    }

    [HttpPost("{id:int}/toggle")]
    [Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.SuperAdministrator)]
    public async Task<IActionResult> Toggle(int id)
    {
        var stamp = await Db.DocumentStamps.FindAsync(id);
        if (stamp is null) return NotFound();
        stamp.IsActive = !stamp.IsActive;
        stamp.UpdatedAt = DateTime.UtcNow;
        stamp.UpdatedByUserId = CurrentUserId;
        await Db.SaveChangesAsync();
        await WriteAuditAsync("Mobile.Stamp.Toggle", $"Stamp #{id} active={stamp.IsActive}.");
        return Ok(new { stamp.Id, stamp.IsActive });
    }

    private static bool IsValidImage(IFormFile file)
    {
        if (file.Length is <= 0 or > 5 * 1024 * 1024) return false;
        var ext = Path.GetExtension(file.FileName);
        if (!AllowedTypes.TryGetValue(ext, out var mime) || !string.Equals(file.ContentType, mime, StringComparison.OrdinalIgnoreCase)) return false;
        using var stream = file.OpenReadStream();
        var bytes = new byte[12];
        var count = stream.Read(bytes, 0, bytes.Length);
        return ext.ToLowerInvariant() switch
        {
            ".png" => count >= 8 && bytes[0] == 137 && bytes[1] == 80 && bytes[2] == 78 && bytes[3] == 71,
            ".jpg" or ".jpeg" => count >= 3 && bytes[0] == 255 && bytes[1] == 216 && bytes[2] == 255,
            ".webp" => count >= 12 && Encoding.ASCII.GetString(bytes, 0, 4) == "RIFF" && Encoding.ASCII.GetString(bytes, 8, 4) == "WEBP",
            _ => false
        };
    }

    private async Task<string?> StoreAsync(IFormFile file)
    {
        if (!IsValidImage(file)) return null;
        var folder = Path.Combine(_env.WebRootPath, "uploads", "stamps");
        Directory.CreateDirectory(folder);
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        var name = $"station-{Guid.NewGuid():N}{ext}";
        await using var output = System.IO.File.Create(Path.Combine(folder, name));
        await file.CopyToAsync(output);
        return $"/uploads/stamps/{name}";
    }
}
