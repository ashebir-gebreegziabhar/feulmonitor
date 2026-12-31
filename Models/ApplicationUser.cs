using Microsoft.AspNetCore.Identity;

namespace GasStationSystem.Models;

// Extends ASP.NET Core Identity's default user with station assignment and profile info.
public class ApplicationUser : IdentityUser
{
    public string FullName { get; set; } = string.Empty;

    // Nullable: Super Admin / Admin / Auditor may not be tied to a single station.
    public int? StationId { get; set; }
    public Station? Station { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>Restricts this account to the mobile API authentication surface.</summary>
    public bool IsMobileUser { get; set; }

    public DateTime? LastMobileLoginAtUtc { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// Static role names used throughout the app (matches Module 2 — User Management).
public static class Roles
{
    public const string SuperAdministrator = "SuperAdministrator";
    public const string Administrator = "Administrator";
    public const string Manager = "Manager";
    public const string StationManager = "StationManager";
    public const string Operator = "Operator";
    public const string StationOperator = Operator; // Existing identity role; display it as "Station Operator".
    public const string Auditor = "Auditor";
    public const string TradeOfficeController = "TradeOfficeController";

    public static readonly string[] All =
    {
        SuperAdministrator, Administrator, Manager, StationManager, Operator, Auditor, TradeOfficeController
    };

    // Only the Super Admin receives and may decide override requests.
    public static readonly string[] CanApproveOverrides = { SuperAdministrator };

    // Roles with unrestricted (all-station) visibility — Feature 5/6 data isolation.
    public static readonly string[] UnrestrictedVisibility =
    {
        SuperAdministrator, Auditor
    };
}
