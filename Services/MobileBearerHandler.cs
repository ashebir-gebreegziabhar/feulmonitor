using System.Security.Claims;
using System.Text.Encodings.Web;
using GasStationSystem.Data;
using GasStationSystem.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace GasStationSystem.Services;

public static class MobileBearerDefaults
{
    public const string Scheme = "MobileBearer";
    public const string SessionClaim = "mobile_session_id";
    public const string PermissionClaim = "mobile_permission";
}

public sealed class MobileBearerHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    private readonly ApplicationDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;

    public MobileBearerHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        ApplicationDbContext db,
        UserManager<ApplicationUser> userManager)
        : base(options, logger, encoder)
    {
        _db = db;
        _userManager = userManager;
    }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers["Authorization"].ToString();
        if (string.IsNullOrWhiteSpace(header) || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return AuthenticateResult.NoResult();

        var rawToken = header[7..].Trim();
        if (rawToken.Length is < 40 or > 256)
            return AuthenticateResult.Fail("Invalid bearer token.");

        var hash = MobileAccessTokenService.Hash(rawToken);
        var now = DateTime.UtcNow;
        var session = await _db.MobileAccessSessions
            .Include(s => s.User)
            .SingleOrDefaultAsync(s => s.TokenHash == hash && s.RevokedAtUtc == null && s.ExpiresAtUtc > now, Context.RequestAborted);
        var user = session?.User;
        if (session is null || user is null || !user.IsActive || (user.LockoutEnd.HasValue && user.LockoutEnd.Value > DateTimeOffset.UtcNow))
            return AuthenticateResult.Fail("Mobile session is expired, revoked, or inactive.");
        var roles = await _userManager.GetRolesAsync(user);
        if (!roles.Any(role => MobileRoles.Supported.Contains(role, StringComparer.Ordinal)))
            return AuthenticateResult.Fail("This account has no mobile role.");
        if (!user.IsMobileUser && roles.Any(role => MobileRoles.StationBound.Contains(role, StringComparer.Ordinal)))
            return AuthenticateResult.Fail("This station account has no mobile access grant.");
        if (!session.LastUsedAtUtc.HasValue || session.LastUsedAtUtc.Value < now.AddMinutes(-5))
        {
            session.LastUsedAtUtc = now;
            await _db.SaveChangesAsync(Context.RequestAborted);
        }

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id),
            new(ClaimTypes.Name, user.UserName ?? user.Email ?? user.Id),
            new("mobile_user", "true"),
            new("station_id", user.StationId?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty),
            new(MobileBearerDefaults.SessionClaim, session.Id.ToString("D"))
        };
        if (!string.IsNullOrWhiteSpace(user.Email)) claims.Add(new Claim(ClaimTypes.Email, user.Email));
        foreach (var role in roles) claims.Add(new Claim(ClaimTypes.Role, role));

        var permissions = await _db.MobileUserPermissions
            .Where(p => p.UserId == user.Id)
            .Select(p => p.PermissionKey)
            .ToListAsync(Context.RequestAborted);
        // Central roles act through web-equivalent permissions on mobile. Station roles keep
        // whatever grants the Super Administrator assigned to their mobile account.
        if (roles.Contains(Roles.SuperAdministrator, StringComparer.Ordinal) || roles.Contains(Roles.Auditor, StringComparer.Ordinal))
            permissions.AddRange(MobilePermissionKeys.All);
        else if (roles.Contains(Roles.TradeOfficeController, StringComparer.Ordinal))
            permissions.AddRange(new[]
            {
                MobilePermissionKeys.VehiclesView, MobilePermissionKeys.TransactionsView,
                MobilePermissionKeys.InvoicesManage, MobilePermissionKeys.DashboardView, MobilePermissionKeys.ReportsView
            });
        foreach (var permission in permissions.Distinct(StringComparer.Ordinal).Where(p => MobilePermissionKeys.All.Contains(p, StringComparer.Ordinal)))
            claims.Add(new Claim(MobileBearerDefaults.PermissionClaim, permission));

        var identity = new ClaimsIdentity(claims, Scheme.Name, ClaimTypes.Name, ClaimTypes.Role);
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, Scheme.Name);
        return AuthenticateResult.Success(ticket);
    }
}

public static class MobilePermissionPolicies
{
    public static string For(string permission) => "MobilePermission:" + permission;
}
