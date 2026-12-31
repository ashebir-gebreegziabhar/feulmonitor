using GasStationSystem.Data;
using GasStationSystem.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GasStationSystem.Controllers;

// Personal notification inbox. Every query is filtered to the signed-in user's own
// notifications, so one user can never read or mark another user's alerts.
[Authorize]
public class NotificationsController : Controller
{
    private readonly ApplicationDbContext _db;
    private readonly UserManager<ApplicationUser> _users;

    public NotificationsController(ApplicationDbContext db, UserManager<ApplicationUser> users)
    {
        _db = db;
        _users = users;
    }

    [HttpGet]
    public async Task<IActionResult> Index(bool unreadOnly = false)
    {
        var userId = _users.GetUserId(User)!;
        var query = _db.Notifications.Where(n => n.TargetUserId == userId);
        if (unreadOnly) query = query.Where(n => !n.IsRead);
        ViewBag.UnreadOnly = unreadOnly;
        return View(await query.OrderByDescending(n => n.CreatedAt).Take(200).ToListAsync());
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkRead(int id)
    {
        var userId = _users.GetUserId(User)!;
        var notification = await _db.Notifications.FirstOrDefaultAsync(n => n.Id == id && n.TargetUserId == userId);
        if (notification is null) return NotFound();
        notification.IsRead = true;
        await _db.SaveChangesAsync();
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkAllRead()
    {
        var userId = _users.GetUserId(User)!;
        var unread = await _db.Notifications.Where(n => n.TargetUserId == userId && !n.IsRead).ToListAsync();
        foreach (var n in unread) n.IsRead = true;
        await _db.SaveChangesAsync();
        TempData["Success"] = "All notifications marked as read.";
        return RedirectToAction(nameof(Index));
    }
}
