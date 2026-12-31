using GasStationSystem.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GasStationSystem.Controllers;

[Authorize(Roles = "Auditor,SuperAdministrator")]
public class AuditController : Controller
{
    private readonly ApplicationDbContext _db;

    public AuditController(ApplicationDbContext db)
    {
        _db = db;
    }

    // Read-only by design — Module 11 requires audit records are never deleted or edited,
    // so this controller intentionally exposes no Create/Edit/Delete actions.
    public async Task<IActionResult> Index(DateTime? from, DateTime? to, string? userId)
    {
        var query = _db.AuditLogs.OrderByDescending(a => a.Timestamp).AsQueryable();

        if (from.HasValue) query = query.Where(a => a.Timestamp >= from.Value);
        if (to.HasValue) query = query.Where(a => a.Timestamp <= to.Value);
        if (!string.IsNullOrWhiteSpace(userId)) query = query.Where(a => a.UserId == userId);

        return View(await query.Take(500).ToListAsync());
    }
}
