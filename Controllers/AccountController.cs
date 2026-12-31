using System.ComponentModel.DataAnnotations;
using GasStationSystem.Models;
using GasStationSystem.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace GasStationSystem.Controllers;

public class LoginViewModel
{
    // ErrorMessage is used as a lookup KEY into SharedResource (see
    // Program.cs -> AddDataAnnotationsLocalization -> DataAnnotationLocalizerProvider),
    // not as literal English text. "{0}" is filled in with the property name.
    [Required(ErrorMessage = "Validation_Required")]
    [EmailAddress(ErrorMessage = "Validation_EmailInvalid")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Validation_Required")]
    public string Password { get; set; } = string.Empty;

    public bool RememberMe { get; set; }
}

[AllowAnonymous]
public class AccountController : Controller
{
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IAuditService _audit;
    private readonly ILoginAppearanceService _loginAppearance;

    public AccountController(
        SignInManager<ApplicationUser> signInManager,
        UserManager<ApplicationUser> userManager,
        IAuditService audit,
        ILoginAppearanceService loginAppearance)
    {
        _signInManager = signInManager;
        _userManager = userManager;
        _audit = audit;
        _loginAppearance = loginAppearance;
    }

    private async Task ApplyLoginAppearanceAsync()
    {
        var appearance = await _loginAppearance.GetAsync();
        ViewBag.LoginBackgroundUrl = appearance.BackgroundImageUrl;
        ViewBag.LoginBrandTitle = appearance.BrandTitle;
        ViewBag.LoginBrandSubtitle = appearance.BrandSubtitle;
    }

    [HttpGet]
    public async Task<IActionResult> Login(string? returnUrl = null)
    {
        ViewData["ReturnUrl"] = returnUrl;
        await ApplyLoginAppearanceAsync();
        return View(new LoginViewModel());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model, string? returnUrl = null)
    {
        await ApplyLoginAppearanceAsync();

        if (!ModelState.IsValid) return View(model);

        var email = model.Email.Trim();
        var user = await _userManager.FindByEmailAsync(email);
        if (user is null)
        {
            ModelState.AddModelError(string.Empty, "Invalid login attempt.");
            return View(model);
        }

        if (user.IsMobileUser)
        {
            ModelState.AddModelError(string.Empty, "This account is configured for the mobile application. Sign in through the mobile app.");
            return View(model);
        }

        if (!user.IsActive)
        {
            ModelState.AddModelError(string.Empty, "This account has been disabled. Contact your administrator.");
            return View(model);
        }

        var result = await _signInManager.PasswordSignInAsync(user.UserName!, model.Password, model.RememberMe, lockoutOnFailure: true);

        if (result.Succeeded)
        {
            await _audit.LogAsync(user!.Id, "Login", ipAddress: HttpContext.Connection.RemoteIpAddress?.ToString());
            return !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)
                ? Redirect(returnUrl)
                : RedirectToAction("Index", "Dashboard");
        }

        if (result.IsLockedOut)
        {
            ModelState.AddModelError(string.Empty, "This account is locked due to multiple failed login attempts. Try again later.");
        }
        else
        {
            ModelState.AddModelError(string.Empty, "Invalid login attempt.");
        }

        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize]
    public async Task<IActionResult> Logout()
    {
        var userId = _userManager.GetUserId(User);
        await _signInManager.SignOutAsync();
        if (userId is not null)
        {
            await _audit.LogAsync(userId, "Logout");
        }
        return RedirectToAction("Login", "Account");
    }

    [HttpGet]
    public IActionResult AccessDenied() => View();

    [Authorize]
    [HttpGet]
    public async Task<IActionResult> Profile()
    {
        var user = await _userManager.GetUserAsync(User);
        return View(user);
    }
}
