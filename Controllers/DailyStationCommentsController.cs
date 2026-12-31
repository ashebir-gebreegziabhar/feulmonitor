using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services.Interfaces;
using GasStationSystem.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GasStationSystem.Controllers;

[Authorize(Roles = "SuperAdministrator,TradeOfficeController")]
public class DailyStationCommentsController : Controller
{
    private readonly ApplicationDbContext _db;
    private readonly IStationScopeService _scope;
    private readonly IAuditService _audit;
    private readonly UserManager<ApplicationUser> _users;

    public DailyStationCommentsController(ApplicationDbContext db, IStationScopeService scope, IAuditService audit, UserManager<ApplicationUser> users)
    { _db = db; _scope = scope; _audit = audit; _users = users; }

    [HttpGet]
    public async Task<IActionResult> Index(int? stationId, DateTime? from, DateTime? to, string? status)
    {
        if (!string.IsNullOrWhiteSpace(status))
        {
            var canonical = StationCommentStatuses.All.FirstOrDefault(x => x.Equals(status, StringComparison.OrdinalIgnoreCase));
            if (canonical is null) return BadRequest("Invalid comment status.");
            status = canonical;
        }
        var visible = await _scope.GetVisibleStationIdsAsync(User);
        if (stationId.HasValue && visible is not null && !visible.Contains(stationId.Value)) return Forbid();
        var query = _db.DailyStationComments.Include(c => c.Station).AsQueryable();
        if (visible is not null) query = query.Where(c => visible.Contains(c.StationId));
        if (stationId.HasValue) query = query.Where(c => c.StationId == stationId.Value);
        if (from.HasValue) query = query.Where(c => c.ReportDate >= from.Value.Date);
        if (to.HasValue) query = query.Where(c => c.ReportDate < to.Value.Date.AddDays(1));
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(c => c.Status == status);
        ViewBag.Stations = await StationChoices(visible);
        var rows = await query.OrderByDescending(c => c.ReportDate).ThenByDescending(c => c.SubmittedAt).Take(500).ToListAsync();
        var ids = rows.SelectMany(c => new[] { c.CreatedByUserId, c.ReviewedByUserId ?? string.Empty, c.LastEditedByUserId ?? string.Empty }).Where(id => id.Length > 0).Distinct().ToList();
        ViewBag.UserNames = await _db.Users.Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        ViewBag.StationId = stationId; ViewBag.From = from?.ToString("yyyy-MM-dd"); ViewBag.To = to?.ToString("yyyy-MM-dd"); ViewBag.Status = status;
        return View(rows);
    }

    [HttpGet, Authorize(Roles = "TradeOfficeController")]
    public async Task<IActionResult> Create()
    {
        var model = new DailyStationCommentInput { Stations = await StationChoices(await _scope.GetVisibleStationIdsAsync(User)) };
        if (model.Stations.Count == 1) model.StationId = model.Stations[0].Id;
        return View(model);
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = "TradeOfficeController")]
    public async Task<IActionResult> Create(DailyStationCommentInput model)
    {
        var visible = await _scope.GetVisibleStationIdsAsync(User);
        if (!model.StationId.HasValue || !await _db.Stations.AnyAsync(s => s.Id == model.StationId.Value && s.IsActive)) ModelState.AddModelError(nameof(model.StationId), "Select an active station.");
        else if (visible is not null && !visible.Contains(model.StationId.Value)) return Forbid();
        model.Comment = model.Comment?.Trim() ?? string.Empty;
        if (!ModelState.IsValid) { model.Stations = await StationChoices(visible); return View(model); }
        var userId = _users.GetUserId(User)!;
        var record = new DailyStationComment { StationId = model.StationId!.Value, ReportDate = DateTime.SpecifyKind(model.ReportDate.Date, DateTimeKind.Utc), Comment = model.Comment, Status = StationCommentStatuses.Pending, CreatedByUserId = userId, SubmittedAt = DateTime.UtcNow };
        _db.DailyStationComments.Add(record);
        await _db.SaveChangesAsync();
        await _audit.LogAsync(userId, "DailyStationComment.Create", $"Comment #{record.Id}; station #{record.StationId}; report date {record.ReportDate:yyyy-MM-dd}.");
        TempData["Success"] = "Daily station comment submitted to the Super Admin.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Details(int id)
    {
        var record = await _db.DailyStationComments.Include(c => c.Station).Include(c => c.Revisions).FirstOrDefaultAsync(c => c.Id == id);
        if (record is null) return NotFound();
        if (!await CanReadAsync(record)) return Forbid();
        ViewBag.CanEdit = User.IsInRole(Roles.SuperAdministrator) || (User.IsInRole(Roles.TradeOfficeController) && record.Status == StationCommentStatuses.Pending && record.CreatedByUserId == _users.GetUserId(User));
        var ids = record.Revisions.Select(r => r.ChangedByUserId).Append(record.CreatedByUserId).Append(record.LastEditedByUserId ?? string.Empty).Append(record.ReviewedByUserId ?? string.Empty).Where(x => x.Length > 0).Distinct().ToList();
        ViewBag.UserNames = await _db.Users.Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        return View(record);
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var record = await _db.DailyStationComments.FirstOrDefaultAsync(c => c.Id == id);
        if (record is null) return NotFound();
        if (!await CanEditAsync(record)) return Forbid();
        return View(new DailyStationCommentInput { Id = record.Id, StationId = record.StationId, ReportDate = record.ReportDate, Comment = record.Comment, Stations = await StationChoices(await _scope.GetVisibleStationIdsAsync(User)) });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(DailyStationCommentInput model)
    {
        if (!model.Id.HasValue) return BadRequest();
        var record = await _db.DailyStationComments.FirstOrDefaultAsync(c => c.Id == model.Id.Value);
        if (record is null) return NotFound();
        if (!await CanEditAsync(record)) return Forbid();
        model.Comment = model.Comment?.Trim() ?? string.Empty;
        if (model.StationId != record.StationId) ModelState.AddModelError(nameof(model.StationId), "A comment cannot be moved to a different station.");
        if (!ModelState.IsValid) { model.Stations = await StationChoices(await _scope.GetVisibleStationIdsAsync(User)); return View(model); }
        var userId = _users.GetUserId(User)!;
        await using var tx = await _db.Database.BeginTransactionAsync();
        _db.DailyStationCommentRevisions.Add(new DailyStationCommentRevision { DailyStationCommentId = record.Id, PreviousComment = record.Comment, PreviousStatus = record.Status, ChangedByUserId = userId, ChangedAt = DateTime.UtcNow });
        record.Comment = model.Comment; record.ReportDate = DateTime.SpecifyKind(model.ReportDate.Date, DateTimeKind.Utc); record.LastEditedByUserId = userId; record.LastEditedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await _audit.LogAsync(userId, "DailyStationComment.Edit", $"Comment #{record.Id}; station #{record.StationId}; prior version stored as revision.");
        await tx.CommitAsync();
        TempData["Success"] = "Comment updated; the previous version remains in its revision history.";
        return RedirectToAction(nameof(Details), new { id = record.Id });
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = "SuperAdministrator")]
    public async Task<IActionResult> MarkReviewed(int id)
    {
        var record = await _db.DailyStationComments.FirstOrDefaultAsync(c => c.Id == id);
        if (record is null) return NotFound();
        if (record.Status != StationCommentStatuses.Pending) { TempData["Error"] = "Only pending comments can be marked reviewed."; return RedirectToAction(nameof(Details), new { id }); }
        var userId = _users.GetUserId(User)!;
        record.Status = StationCommentStatuses.Reviewed; record.ReviewedByUserId = userId; record.ReviewedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await _audit.LogAsync(userId, "DailyStationComment.Review", $"Comment #{id}; station #{record.StationId}; status Pending -> Reviewed.");
        TempData["Success"] = "Comment marked as reviewed.";
        return RedirectToAction(nameof(Details), new { id });
    }

    private async Task<bool> CanReadAsync(DailyStationComment record) =>
        User.IsInRole(Roles.SuperAdministrator) || await _scope.CanAccessStationAsync(User, record.StationId);

    private async Task<bool> CanEditAsync(DailyStationComment record)
    {
        if (User.IsInRole(Roles.SuperAdministrator)) return true;
        return User.IsInRole(Roles.TradeOfficeController) && record.Status == StationCommentStatuses.Pending
            && record.CreatedByUserId == _users.GetUserId(User) && await _scope.CanAccessStationAsync(User, record.StationId);
    }

    private async Task<List<StationOption>> StationChoices(List<int>? visible)
    {
        var query = _db.Stations.Where(s => s.IsActive).AsQueryable();
        if (visible is not null) query = query.Where(s => visible.Contains(s.Id));
        return await query.OrderBy(s => s.Name).Select(s => new StationOption(s.Id, s.Name)).ToListAsync();
    }
}
