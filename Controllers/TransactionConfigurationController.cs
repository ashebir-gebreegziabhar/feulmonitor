using GasStationSystem.Data;
using GasStationSystem.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using GasStationSystem.Services.Interfaces;

namespace GasStationSystem.Controllers;

[Authorize(Roles = "SuperAdministrator")]
public class TransactionConfigurationController : Controller
{
    private readonly ApplicationDbContext _db; private readonly IAuditService _audit; private readonly UserManager<ApplicationUser> _users;
    public TransactionConfigurationController(ApplicationDbContext db, IAuditService audit, UserManager<ApplicationUser> users) { _db=db; _audit=audit; _users=users; }
    [HttpGet] public async Task<IActionResult> Index() => View(await _db.ConfiguredPaymentMethods.OrderBy(p => p.Name).ToListAsync());
    [HttpPost, ValidateAntiForgeryToken] public async Task<IActionResult> SavePayment(int? id,string name,string category,bool requiresReference,bool? isActive=null)
    { name=(name??"").Trim(); category ??= "Other"; if(name.Length is <2 or >100||category is not ("Bank" or "Mobile" or "Cash" or "Other"))return BadRequest(); var p=id.HasValue?await _db.ConfiguredPaymentMethods.FindAsync(id.Value):null; var old=p is null?"none":$"{p.Name}/{p.Category}/ref={p.RequiresReference}/active={p.IsActive}"; if(p is null){p=new ConfiguredPaymentMethod();_db.ConfiguredPaymentMethods.Add(p);} p.Name=name;p.Category=category;p.RequiresReference=requiresReference;p.IsActive=isActive ?? p.IsActive;p.UpdatedAt=DateTime.UtcNow;p.UpdatedByUserId=_users.GetUserId(User)!;try{await _db.SaveChangesAsync();}catch(DbUpdateException){_db.ChangeTracker.Clear();ModelState.AddModelError("Name","Payment method name already exists.");return await Index();}await _audit.LogAsync(p.UpdatedByUserId,"PaymentMethod.Update",$"old={old}; new={name}/{category}/ref={requiresReference}/active={p.IsActive}");return RedirectToAction(nameof(Index)); }
    [HttpPost, ValidateAntiForgeryToken] public async Task<IActionResult> TogglePayment(int id) { var p=await _db.ConfiguredPaymentMethods.FindAsync(id);if(p is null)return NotFound();var old=p.IsActive;p.IsActive=!old;p.UpdatedAt=DateTime.UtcNow;p.UpdatedByUserId=_users.GetUserId(User)!;await _db.SaveChangesAsync();await _audit.LogAsync(p.UpdatedByUserId,"PaymentMethod.Toggle",$"{p.Name}: {old} -> {p.IsActive}");return RedirectToAction(nameof(Index)); }
}
