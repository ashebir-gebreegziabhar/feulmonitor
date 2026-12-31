using GasStationSystem.Data;
using GasStationSystem.Models;
using GasStationSystem.Services;
using GasStationSystem.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GasStationSystem.Controllers.Api;

/// <summary>Read-only audit trail for Auditors and the Super Administrator.</summary>
[Route("api/mobile/audit")]
[Authorize(AuthenticationSchemes = MobileBearerDefaults.Scheme, Roles = Roles.SuperAdministrator + "," + Roles.Auditor)]
public class MobileAuditController : MobileApiBaseController
{
    public MobileAuditController(ApplicationDbContext db, IStationScopeService stationScope, IAuditService audit,
        UserManager<ApplicationUser> users) : base(db, stationScope, audit, users) { }

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? action, [FromQuery] string? userId, [FromQuery] string? q,
        [FromQuery] DateTime? fromUtc, [FromQuery] DateTime? toUtc, [FromQuery] int? take, [FromQuery] int? beforeId)
    {
        var query = Db.AuditLogs.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(action))
        {
            var term = action.Trim();
            query = query.Where(l => l.Action.StartsWith(term));
        }
        if (!string.IsNullOrWhiteSpace(userId)) query = query.Where(l => l.UserId == userId);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim();
            query = query.Where(l => l.Details != null && EF.Functions.ILike(l.Details, $"%{term}%"));
        }
        if (fromUtc.HasValue) query = query.Where(l => l.Timestamp >= fromUtc.Value);
        if (toUtc.HasValue) query = query.Where(l => l.Timestamp <= toUtc.Value);
        if (beforeId is > 0) query = query.Where(l => l.Id < beforeId.Value);

        var rows = await query.OrderByDescending(l => l.Timestamp).ThenByDescending(l => l.Id)
            .Take(PageSize(take, 100, 500)).ToListAsync();
        var ids = rows.Select(l => l.UserId).Distinct().ToList();
        var names = await Db.Users.Where(u => ids.Contains(u.Id)).Select(u => new { u.Id, u.FullName }).ToDictionaryAsync(u => u.Id, u => u.FullName);
        return Ok(rows.Select(l => new
        {
            l.Id, l.UserId, userName = names.TryGetValue(l.UserId, out var n) ? n : l.UserId,
            l.Action, l.Details, l.IpAddress, l.Timestamp
        }));
    }

    [HttpGet("actions")]
    public async Task<IActionResult> Actions()
    {
        var actions = await Db.AuditLogs.AsNoTracking().Select(l => l.Action).Distinct().OrderBy(a => a).ToListAsync();
        return Ok(actions);
    }
}
