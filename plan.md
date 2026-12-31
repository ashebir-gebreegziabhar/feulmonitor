# Vehicle Management Restrictions and Mobile User Controller

## Scope and approach

Continue from the user-uploaded ASP.NET Core MVC / C# / EF Core / PostgreSQL project, preserving its current route structure, relationships, authentication, station/fuel restriction rules, role assignments, override workflow, financial snapshots, and theme. For the existing `Operator` role (also named `StationOperator` in user-facing code), provide global vehicle-registry read access and registration of new vehicles, while prohibiting edits, deletes, and status changes to existing vehicles. Preserve Super Administrator capabilities and all permissions of any other roles.

Enforce vehicle write permissions at the controller and through a shared vehicle-management service. Route both registration paths—`VehiclesController.Create` and `FuelTransactionsController.RegisterVehicle`—through shared server-side maximum-fuel validation. Require a numeric limit above zero, reject missing/unparseable/zero/negative inputs, show the specified clear message, and do not persist an invalid registration. Keep existing category and fuel-selection rules.

Add Super-Admin-only Mobile User Management using the existing ASP.NET Identity accounts, existing operational roles and station assignments. Persist an `IsMobileUser` marker and mobile last-login time on Identity users, per-user grants for the seven named mobile capabilities, and hashed, expiring, revocable mobile access-session records. The MVC module creates and edits mobile users (name, username, email, phone, one active station, safe operational role, active state and permission grants), resets passwords, revokes sessions, and shows dashboard totals, station/role/permission/account status and last login. All account and grant changes are audit logged.

Expose attribute-routed `/api/mobile/auth` login/logout/me/password-change endpoints and guarded mobile APIs for the supported operations. A bearer authentication handler looks up each opaque token by its SHA-256 hash on every request, verifies the session expiry/revocation and current active mobile account, and reloads current Identity roles, station and permission grants. Thus permission, role or station changes apply to the next API request; deactivation revokes sessions. API endpoints enforce the corresponding permission and assigned station server-side. Keep mobile identities out of the browser-cookie login flow. Use only the existing ASP.NET Core backend and PostgreSQL; do not add a separate framework or identity system.

## Project structure

- `Controllers/VehiclesController.cs` owns role-gated registry listing and registration/edit/status routes.
- `Controllers/FuelTransactionsController.cs` owns the POS quick-registration path; it must use the same vehicle policy and limit rules.
- `Models/Vehicle.cs` is the shared registry entity; its category, fuel, status, restriction, and relationship behavior must remain compatible.
- `Services/Interfaces/IVehicleManagementService.cs` and `Services/VehicleManagementService.cs` centralize register/manage authorization and guarded persistence.
- `Views/Vehicles/` and the inline form in `Views/FuelTransactions/Search.cshtml` supply consistent client-side required/min/step validation and field-level errors.
- `Program.cs` registers the service; `Navigation/MenuBuilder.cs` retains the existing role-aware Vehicle Registry entry.
- `Controllers/MobileUsersController.cs` and `Views/MobileUsers/` provide the Super Admin monitoring and account/grant workflows; reuse ASP.NET Identity and `IAuditService`.
- `Models/MobileUserPermission.cs` and `Models/MobileAccessSession.cs` store granular grants and revocable expiring sessions; `ApplicationUser` holds the mobile-account marker and last-login timestamp.
- `Controllers/Api/MobileAuthController.cs` and `Controllers/Api/MobileDataController.cs`, plus `Services/MobileAccessTokenService.cs` and `Services/MobileBearerHandler.cs`, provide token lifecycle and permission/station-protected JSON routes. Register attribute routes and policies in `Program.cs`.
- A forward-only EF Core migration adds these fields and tables without deleting or rewriting existing Identity or business rows; update the model snapshot to match.

## Design and compatibility

Retain the existing reference-inspired charcoal sidebar, blue/orange highlights, pale workspace, bundled typography, Bootstrap MVC forms, and responsive layouts. Reuse its components and do not add a client-side framework. Keep existing category configuration, refill enforcement, audit behavior, and admin operations. Mobile management must use the application's existing ASP.NET Identity users and role model.
