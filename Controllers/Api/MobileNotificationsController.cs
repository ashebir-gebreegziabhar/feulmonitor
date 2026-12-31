using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services;
using GasStationSystem.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GasStationSystem.Controllers.Api;

/// <summary>Per-user notification inbox. Mirrors the web inbox: only rows targeted at the caller.</summary>
[Route("api/mobile/notifications")]
[Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme)]
public class MobileNotificationsController : MobileApiBaseController
{
    public MobileNotificationsController(ApplicationDbContext db, IStationScopeService stationScope, IAuditService audit,
        UserManager<ApplicationUser> users) : base(db, stationScope, audit, users) { }

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] bool unreadOnly = false, [FromQuery] int? take = null, [FromQuery] int? beforeId = null)
    {
        var query = Db.Notifications.AsNoTracking().Where(n => n.TargetUserId == CurrentUserId);
        if (unreadOnly) query = query.Where(n => !n.IsRead);
        if (beforeId is > 0) query = query.Where(n => n.Id < beforeId.Value);
        var rows = await query.OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id)
            .Take(PageSize(take, 50, 200)).ToListAsync();
        var unread = await Db.Notifications.CountAsync(n => n.TargetUserId == CurrentUserId && !n.IsRead);
        return Ok(new
        {
            unreadCount = unread,
            items = rows.Select(n => new { n.Id, type = n.Type.ToString(), n.Message, n.IsRead, n.CreatedAt })
        });
    }

    [HttpGet("unread-count")]
    public async Task<IActionResult> UnreadCount()
    {
        var unread = await Db.Notifications.CountAsync(n => n.TargetUserId == CurrentUserId && !n.IsRead);
        return Ok(new { unreadCount = unread });
    }

    [HttpPost("{id:int}/read")]
    public async Task<IActionResult> MarkRead(int id)
    {
        var notification = await Db.Notifications.FirstOrDefaultAsync(n => n.Id == id && n.TargetUserId == CurrentUserId);
        if (notification is null) return NotFound();
        if (!notification.IsRead)
        {
            notification.IsRead = true;
            await Db.SaveChangesAsync();
        }
        var unread = await Db.Notifications.CountAsync(n => n.TargetUserId == CurrentUserId && !n.IsRead);
        return Ok(new { id, isRead = true, unreadCount = unread });
    }

    [HttpPost("read-all")]
    public async Task<IActionResult> MarkAllRead()
    {
        var rows = await Db.Notifications.Where(n => n.TargetUserId == CurrentUserId && !n.IsRead).ToListAsync();
        foreach (var row in rows) row.IsRead = true;
        if (rows.Count > 0) await Db.SaveChangesAsync();
        return Ok(new { marked = rows.Count, unreadCount = 0 });
    }
}
