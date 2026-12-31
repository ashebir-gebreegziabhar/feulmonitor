namespace GasStationSystem.Models;

/// <summary>Roles the mobile application understands, and which of them require a station assignment.</summary>
public static class MobileRoles
{
    public static readonly string[] Supported =
    {
        Roles.SuperAdministrator, Roles.TradeOfficeController, Roles.StationManager, Roles.Operator, Roles.Auditor
    };

    // Station Manager and Operator work at one station; central roles span the network
    // (Trade Office still sees only stations assigned to them through AdminStationAssignments).
    public static readonly string[] StationBound = { Roles.StationManager, Roles.Operator };
}

/// <summary>Permission keys evaluated by the server for each mobile API request.</summary>
public static class MobilePermissionKeys
{
    public const string VehiclesView = "Vehicles.View";
    public const string VehiclesRegister = "Vehicles.Register";
    public const string TransactionsView = "Transactions.View";
    public const string FuelDispense = "Fuel.Dispense";
    public const string InvoicesManage = "Invoices.Manage";
    public const string DashboardView = "Dashboard.View";
    public const string ReportsView = "Reports.View";

    public static readonly string[] All =
    {
        VehiclesView, VehiclesRegister, TransactionsView, FuelDispense,
        InvoicesManage, DashboardView, ReportsView
    };

    public static string Label(string key) => key switch
    {
        VehiclesView => "View registered vehicles",
        VehiclesRegister => "Register new vehicles",
        TransactionsView => "View fuel transactions",
        FuelDispense => "Dispense fuel",
        InvoicesManage => "Generate and view invoices",
        DashboardView => "View station dashboard",
        ReportsView => "View permitted reports",
        _ => key
    };
}

/// <summary>A per-account mobile permission grant, resolved from PostgreSQL on every request.</summary>
public sealed class MobileUserPermission
{
    public int Id { get; set; }
    public string UserId { get; set; } = string.Empty;
    public ApplicationUser? User { get; set; }
    public string PermissionKey { get; set; } = string.Empty;
    public DateTime GrantedAtUtc { get; set; } = DateTime.UtcNow;
    public string? GrantedByUserId { get; set; }
}

/// <summary>Opaque bearer session. Only a SHA-256 digest of the client token is persisted.</summary>
public sealed class MobileAccessSession
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string UserId { get; set; } = string.Empty;
    public ApplicationUser? User { get; set; }
    public string TokenHash { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? RevokedAtUtc { get; set; }
    public DateTime? LastUsedAtUtc { get; set; }
    public string? CreatedFromIp { get; set; }
}
