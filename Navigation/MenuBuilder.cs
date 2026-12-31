using System.Security.Claims;
using GasStationSystem.Models;

namespace GasStationSystem.Navigation;

public static class MenuBuilder
{
    // The whole sidebar, as data rather than markup. Adding a new module later means
    // adding one NavItem here — the recursive renderer in _Layout.cshtml (and every
    // localization/active-state/collapse behavior around it) needs no changes to support
    // arbitrarily deep nesting.
    public static List<NavItem> BuildFullTree() => new()
    {
        new NavItem { LabelKey = "Nav_Dashboard", Icon = "bi-speedometer2", Controller = "Dashboard", Action = "Index", Tone = "orange" },

        // Override requests: the Trade Office Controller creates and tracks them, the Super Admin
        // alone approves or rejects them, and the Auditor may review the history.
        new NavItem
        {
            LabelKey = "Nav_OverrideRequests",
            Icon = "bi-key-fill",
            Children =
            {
                new NavItem { LabelKey = "Nav_OverrideRequest", Icon = "bi-plus-square", Controller = "Override", Action = "SearchVehicle", Roles = new[] { Roles.TradeOfficeController } },
                new NavItem { LabelKey = "Nav_MyOverrideRequests", Icon = "bi-card-checklist", Controller = "Override", Action = "MyRequests", Roles = new[] { Roles.TradeOfficeController } },
                new NavItem { LabelKey = "Nav_OverrideApprovals", Icon = "bi-patch-check-fill", Controller = "Override", Action = "Pending", Roles = new[] { Roles.SuperAdministrator } },
                new NavItem { LabelKey = "Override History", Icon = "bi-clock-history", Controller = "Override", Action = "History", Roles = new[] { Roles.TradeOfficeController, Roles.Auditor, Roles.SuperAdministrator } },
            }
        },

        new NavItem
        {
            LabelKey = "Nav_Operations",
            Icon = "bi-fuel-pump-fill",
            Children =
            {
                new NavItem { LabelKey = "Nav_FuelSalesPOS", Icon = "bi-fuel-pump", Controller = "FuelTransactions", Action = "Search", Roles = new[] { Roles.Operator } },
                new NavItem { LabelKey = "Nav_TransactionHistory", Icon = "bi-clock-history", Controller = "FuelTransactions", Action = "Index", Roles = new[] { Roles.SuperAdministrator, Roles.Operator } },
                new NavItem { LabelKey = "Nav_VehicleRegistry", Icon = "bi-car-front-fill", Controller = "Vehicles", Action = "Index", Roles = new[] { Roles.SuperAdministrator, Roles.Operator } },
                new NavItem { LabelKey = "Vehicle Categories", Icon = "bi-tags-fill", Controller = "VehicleCategories", Action = "Index", Roles = new[] { Roles.SuperAdministrator } },
            }
        },

        new NavItem
        {
            LabelKey = "Nav_StationManagement",
            Icon = "bi-building",
            Roles = new[] { Roles.SuperAdministrator, Roles.TradeOfficeController, Roles.Operator },
            Children =
            {
                new NavItem { LabelKey = "Nav_StationsPumps", Icon = "bi-building", Controller = "Stations", Action = "Index" },
                new NavItem { LabelKey = "Nav_StationsMap", Icon = "bi-geo-alt-fill", Controller = "Stations", Action = "Map" },
                new NavItem { LabelKey = "Nav_FuelPrices", Icon = "bi-tag-fill", Controller = "Prices", Action = "Index" },
                new NavItem { LabelKey = "Nav_TankInventory", Icon = "bi-database-fill", Controller = "Inventory", Action = "Index", Roles = new[] { Roles.SuperAdministrator, Roles.TradeOfficeController } },
                new NavItem { LabelKey = "Daily Station Comments", Icon = "bi-chat-left-text", Controller = "DailyStationComments", Action = "Index", Roles = new[] { Roles.SuperAdministrator, Roles.TradeOfficeController } },
            }
        },

        new NavItem
        {
            LabelKey = "Nav_StampsDocuments",
            Icon = "bi-patch-check-fill",
            Children =
            {
                new NavItem { LabelKey = "Station Stamp Management", Icon = "bi-patch-check", Controller = "StampManagement", Action = "Index", Roles = new[] { Roles.SuperAdministrator, Roles.Operator } },
                new NavItem { LabelKey = "Trade Office Stamp", Icon = "bi-patch-check-fill", Controller = "StampManagement", Action = "TradeOffice", Roles = new[] { Roles.SuperAdministrator } },
            }
        },

        new NavItem
        {
            LabelKey = "Nav_BillingReports",
            Icon = "bi-receipt-cutoff",
            Children =
            {
                new NavItem { LabelKey = "Nav_BillingHistory", Icon = "bi-receipt-cutoff", Controller = "Invoices", Action = "Index", Roles = new[] { Roles.SuperAdministrator, Roles.Operator } },
                new NavItem { LabelKey = "Nav_RefillReports", Icon = "bi-bar-chart-fill", Controller = "Reports", Action = "Index", Roles = new[] { Roles.SuperAdministrator, Roles.TradeOfficeController, Roles.Auditor } },
                new NavItem { LabelKey = "Service Charge & Tax Monitoring", Icon = "bi-graph-up", Controller = "FinancialMonitoring", Action = "Index", Roles = new[] { Roles.SuperAdministrator, Roles.TradeOfficeController, Roles.Operator, Roles.Auditor } },
            }
        },

        new NavItem
        {
            LabelKey = "Nav_Administration",
            Icon = "bi-shield-lock-fill",
            Tone = "slate",
            Roles = new[] { Roles.SuperAdministrator, Roles.Auditor },
            Children =
            {
                new NavItem { LabelKey = "Nav_AdminRegistration", Icon = "bi-person-badge-fill", Controller = "Users", Action = "Index", Roles = new[] { Roles.SuperAdministrator } },
                new NavItem { LabelKey = "Mobile User Management", Icon = "bi-phone-fill", Controller = "MobileUsers", Action = "Index", Roles = new[] { Roles.SuperAdministrator } },
                new NavItem { LabelKey = "Nav_VmvManagement", Icon = "bi-shield-fill-check", Controller = "Vmv", Action = "Index", Roles = new[] { Roles.SuperAdministrator } },
                new NavItem { LabelKey = "Nav_RefillThresholds", Icon = "bi-sliders", Controller = "Thresholds", Action = "Index", Roles = new[] { Roles.SuperAdministrator } },
                new NavItem { LabelKey = "Nav_ReceiptTemplates", Icon = "bi-receipt", Controller = "Settings", Action = "Receipt", Roles = new[] { Roles.SuperAdministrator } },
                new NavItem { LabelKey = "Nav_LoginAppearance", Icon = "bi-image-fill", Controller = "Settings", Action = "Appearance", Roles = new[] { Roles.SuperAdministrator } },
                new NavItem { LabelKey = "Payment Methods", Icon = "bi-credit-card", Controller = "TransactionConfiguration", Action = "Index", Roles = new[] { Roles.SuperAdministrator } },
                new NavItem { LabelKey = "Station Service Charges & Tax", Icon = "bi-cash-coin", Controller = "StationFinancialConfiguration", Action = "Index", Roles = new[] { Roles.SuperAdministrator } },
                new NavItem { LabelKey = "Nav_AuditLogs", Icon = "bi-journal-text", Controller = "Audit", Action = "Index", Roles = new[] { Roles.Auditor, Roles.SuperAdministrator } },
            }
        },
    };

    /// <summary>
    /// Filters the tree down to what this user may see: a leaf is kept if its Roles
    /// allow the user (or Roles is null); a parent is kept only if at least one of its
    /// (recursively filtered) children survives, or it's a leaf that passed on its own.
    /// </summary>
    public static List<NavItem> FilterVisible(List<NavItem> items, ClaimsPrincipal user)
    {
        var result = new List<NavItem>();

        foreach (var item in items)
        {
            var roleAllowed = item.Roles is null || item.Roles.Any(user.IsInRole);
            if (!roleAllowed) continue;

            if (item.IsLeaf)
            {
                result.Add(item);
                continue;
            }

            var visibleChildren = FilterVisible(item.Children, user);
            if (visibleChildren.Count > 0)
            {
                result.Add(new NavItem
                {
                    LabelKey = item.LabelKey,
                    Icon = item.Icon,
                    Controller = item.Controller,
                    Action = item.Action,
                    Roles = item.Roles,
                    Tone = item.Tone,
                    Children = visibleChildren
                });
            }
        }

        return result;
    }

    /// <summary>True if this item or any descendant matches the current controller/action.</summary>
    public static bool ContainsActive(NavItem item, string currentController, string currentAction)
    {
        if (IsActive(item, currentController, currentAction)) return true;
        return item.Children.Any(c => ContainsActive(c, currentController, currentAction));
    }

    public static bool IsActive(NavItem item, string currentController, string currentAction)
    {
        if (item.Controller is null) return false;
        if (!item.Controller.Equals(currentController, StringComparison.OrdinalIgnoreCase)) return false;
        return item.Action is null || item.Action.Equals(currentAction, StringComparison.OrdinalIgnoreCase);
    }
}
