# Gas Station 3-Day Refill Restriction and Tracking System

ASP.NET Core MVC (.NET 10) + PostgreSQL implementation of the system described in the
project plan: centralized vehicle registry, 72-hour refill restriction engine, manager
override workflow, fuel POS, inventory tracking, dashboards, reporting, and audit logs.

## Mobile application

A Flutter Android/iOS client ships alongside this backend in `../GasStationMobile`.
It authenticates against the same Identity accounts and uses the `/api/mobile/*`
endpoints (`MobileAuthController`, `MobileStationsController`, `MobileVehiclesController`,
`MobileDispensersController`, `MobileDataController`, `MobileOverridesController`,
`MobileInventoryController`, `MobileReportsController`, `MobileConfigurationController`,
`MobileUsersApiController`, `MobileStampsController`, `MobileAuditController`,
`MobileNotificationsController`). Business rules and money calculations stay in the
existing services; the API only projects them for mobile clients. See
`../GasStationMobile/README.md` for setup, role access, and deployment.

## What's implemented

**Fully functional:**
- ASP.NET Core Identity authentication with 6 roles (Super Administrator, Administrator,
  Manager, Station Manager, Operator, Auditor) and role-based authorization on every controller
- Centralized vehicle registry (unique plate numbers across all stations)
- **The 72-hour refill restriction engine** (`Services/RefillRestrictionService.cs`) — the
  core of the system. Looks up a vehicle's last transaction across all stations and blocks
  refills inside the 72-hour window
- Manager override workflow: operators request an override on a blocked vehicle, managers
  see a pending queue and approve/reject, every action is audit-logged
- Fuel POS: plate lookup → eligibility check → station/pump/fuel-type selection → sale
  recording → inventory deduction → printable receipt
- Real-time notifications over SignalR (override requests pushed to managers live)
- Dashboard with live widgets and a Chart.js daily-revenue chart
- Append-only audit log (no update/delete actions exist on `AuditController` by design)
- Station/pump/tank management, vehicle CRUD

**Scaffolded but intentionally minimal** (extend as needed):
- Reporting exports (QuestPDF/ClosedXML packages are wired into the `.csproj` but no
  report-generation controller actions are written yet)
- Inventory delivery entry UI (the `FuelPurchase`/`InventorySnapshot` models and DbSets
  exist; no controller/views yet)
- User management UI (roles + Identity are fully wired; no `UsersController` CRUD yet)

## Enterprise features (multi-station enhancement)

Beyond the original module set, the system now implements:

1. **Override Auto-Authorization** — an approved-but-unconsumed override automatically
   lifts the 72-hour restriction for exactly one refill. The moment that refill is
   recorded, the override is marked consumed and the vehicle falls back under the
   normal policy — no standing exemption. Approval is restricted to **Regional
   Manager** and **Super Administrator** roles only; Station Administrators/Operators
   can submit requests and track their own via **My Override Requests**, but cannot
   approve them (even their own).
2. **Station-Specific Fuel Pricing** — each station maintains its own price per fuel
   type (`Prices` menu), with a full history (previous price, new price, effective
   date, who changed it) and support for future-dated scheduled price changes. Every
   refill automatically charges the selling station's current price.
3. **Configurable Tank Refill Thresholds** (`Thresholds` menu) — rules can scope to a
   specific vehicle, a vehicle category, a fuel type, or a whole station (most specific
   wins), enforcing both a "must retain at least X in the tank after this refill" floor
   and an optional hard cap on quantity per refill. Always enforced regardless of
   configured rules: a sale can never exceed the tank's current stock or the vehicle's
   own maximum fuel limit.
4. **Customizable Vehicle Refill Reports** (`Reports` menu) — one unified, filterable
   report (date range with Daily/Weekly/Monthly presets, station, fuel type, status,
   plate search) covering every refill "event": successful sales, override-approved
   sales, pending override requests, rejected overrides, and pure 72-hour blocks.
   Exports to Excel (ClosedXML) and PDF (QuestPDF), plus browser printing.
5. **Station-Based Administration & Data Isolation** — `IStationScopeService` restricts
   Station Administrators/Operators to their assigned station's dashboard, transaction
   history, prices, and reports. Station Operators can browse the complete vehicle registry;
   only Super Administrators may edit or disable an existing vehicle.
   Super Administrator, Administrator, Regional Manager, and Auditor see everything.
6. Station data visibility is enforced at the query level in each controller (not just
   hidden in the UI), so a restricted user can't reach another station's data by
   guessing a URL — `StationsController`/`PricesController` actions call
   `CanAccessStationAsync` and return `403 Forbidden` otherwise.

### Database migrations

This project has tracked PostgreSQL EF Core migrations. Keep migration history intact;
do not delete or regenerate the `Migrations/` folder. Startup applies pending migrations
with `Database.MigrateAsync()`. For production, review and apply migrations through the
deployment process rather than relying on application startup.

### Known simplifications (call these out if this goes to production)

- Override requests aren't stored with a station ID (a vehicle isn't tied to one
  station), so the dashboard's "pending overrides" count for a scoped Station
  Administrator is inferred from which vehicles have refueled at that station —
  not a hard link. Fine for the current model; revisit if overrides need to be
  station-exclusive.
- The refill report shows pending/rejected overrides as separate rows from the
  eventual sale; once an approved override is consumed, the resulting
  `FuelTransaction` row (status "OverrideApproved") is what shows up — there's no
  separate "approved but still waiting to be used" report row today.
- No UI yet to assign a Station Administrator/Operator to a station after account
  creation — set `ApplicationUser.StationId` directly (via a quick DB update or by
  extending `DbInitializer`) until a Users management screen is built.

## Billing, inventory & station-management upgrade

A third wave of features on top of the enterprise multi-station work above:

1. **Automatic Vehicle Authorization After Override Approval** — same auto-consume
   mechanism as before, now also surfaced as a visible **Vehicle Status** column in the
   registry (Authorized / Restricted (72h) / Override Requested / Authorized for Refill
   (Override) / Restricted (Restarted After Override)). This status is *derived* on every
   page load from the actual transaction/override records — it's never stored, so it can
   never drift out of sync with what the restriction engine would actually decide.
2. **Super Admin Station Management** — `Station` now carries StationCode, Region, City,
   Email, an assigned Station Administrator, and a per-station tax rate. Only Super
   Administrator/Administrator can create, activate/deactivate, or delete stations
   (delete is blocked if the station has any sales, deliveries, or price history — the
   UI tells you to deactivate instead). `Stations → Assign Admin` ties a Station
   Administrator's account to that station, which also sets their data-isolation scope.
3. **Underground Tank Refill Management** (`Tank Inventory` menu) — record supplier
   deliveries (quantity, cost, supplier, reference #, remarks) against a specific tank;
   the tank's live level updates automatically and every delivery is logged with its
   before/after level for a self-documenting history. The inventory dashboard shows
   opening stock, received/sold today, sold this month, and low/critical stock flags —
   all computed live from transaction and delivery records, not manually maintained.
4. **Billing System** — every completed sale now generates a real `Invoice` with a
   gapless daily-sequenced number (`INV-yyyyMMdd-000001`), configurable per-station tax,
   optional discount, and a choice of 8 payment methods. `Billing History` supports
   search/filter (date, station, plate, customer) and Excel export; any invoice can be
   reprinted or re-exported as PDF from there.
5. **Customizable Invoice Receipt** — Super Admin (`Receipt Templates` menu) edits a
   system-wide default receipt template (company name/logo/address/footer/thank-you
   message/return policy/paper width/font size), and can set a per-station override from
   that station's page. The print view (`Invoices/Print`) renders entirely from these
   settings — no code changes needed to rebrand a receipt. Paper width switches between
   58mm/80mm thermal and A4 layouts via CSS; PDF export uses the same settings.

### What's simplified here (be aware before relying on this in production)

- **Invoice numbering** uses a same-day count query, not a database sequence — under
  genuinely concurrent checkouts this can theoretically produce a duplicate on the exact
  same request tick. The unique index on `InvoiceNumber` means a collision would fail
  loudly (a 500, not a silent duplicate), but a production deployment should switch this
  to a Postgres sequence or a serializable transaction.
- **QR/barcode on receipts** is a labeled placeholder, not a real generated code — wire
  in a library like `QRCoder` if you need scannable codes.
- **Email invoices** and **thermal printer driver integration** aren't implemented —
  the "thermal printer support" here means the receipt renders correctly at 58mm/80mm
  widths for browser printing, not a direct ESC/POS printer connection.
- The unique index on `ReceiptSettings.StationId` doesn't stop Postgres from allowing
  more than one `NULL` (global-default) row at the DB level, since Postgres treats NULLs
  as distinct for uniqueness. The service layer always reads/updates the first one it
  finds, so this only matters if something bypasses `IReceiptSettingsService` directly.

## Admin Registration & multi-station scoping upgrade

1. **Station scoping is now multi-station, not single-station.** Every controller that
   restricts data by station (`Dashboard`, `Stations`, `Vehicles`, `Prices`,
   `Inventory`, `Reports`, `Invoices`, `FuelTransactions`) was upgraded from "this
   admin sees one station" to "this admin sees a *set* of stations" —
   `IStationScopeService.GetVisibleStationIdsAsync` returns `null` for unrestricted
   roles (Super Admin/Administrator/Regional Manager/Auditor) or the actual list of
   station IDs a restricted user can see (their primary station + any additional
   stations granted below). `CanAccessStationAsync` still exists for single-station
   permission checks (create/edit/delete-style actions) and now checks list membership.
2. **Admin Registration** (`Admin Registration` menu, Super Administrator only) —
   register new **Station Admin** (full station control: inventory, prices, tank
   refills, vehicle management, billing, station reports — mapped to the existing
   `StationManager` role) or **Assistant Admin** (day-to-day sales/billing only —
   mapped to the existing `Operator` role) accounts. Each registration captures full
   name, email, phone, username, and password through ASP.NET Core Identity, assigns a
   **primary station**, and optionally one or more **additional stations** via the new
   `AdminStationAssignment` table.
3. **Admin Management** — edit an administrator's info, role, and station
   assignment(s); activate/deactivate their account (deactivated accounts are blocked
   at login — see `AccountController.Login`); reset their password directly (Super
   Admin sets it immediately via `UserManager`, no email/token round-trip); delete the
   account entirely (their assigned-stations rows are cleaned up first; historical
   records like past transactions/audit entries keep the user ID as a plain string, so
   deleting an account never breaks referential integrity or erases the audit trail).
4. **Security** — `RequireUniqueEmail` is now enabled on Identity (usernames were
   already unique by default), so duplicate usernames/emails are rejected both with a
   friendly inline message and, as a backstop, by Identity itself. Every create, edit,
   password reset, and activate/deactivate/delete action is written to the audit log.

### Not implemented (flag if you need these)

- No email is sent when an account is created, deactivated, or has its password reset
  — the Super Admin currently has to communicate new credentials out of band.
- No self-service "forgot password" flow for Station Admins — password resets are
  always Super-Admin-initiated from this screen.
- `AdminStationAssignment` has no UI-level cap on how many stations one account can be
  granted; that's intentional (matches "station(s)" in the spec) but worth a business
  rule if you want to restrict it later.

### Admin station assignment schema

`AdminStationAssignments` is part of the tracked EF Core migration chain and is keyed
uniquely on `(UserId, StationId)`. Preserve existing migration history and add only
forward migrations for future schema changes.

## Multi-language support & enhanced sidebar navigation

1. **Localization (English + Amharic)** — built on ASP.NET Core's standard
   `IStringLocalizer` pipeline, centered on **one shared resource file pair**
   (`Resources/SharedResource.resx` = English/default, `Resources/SharedResource.am.resx`
   = Amharic) rather than one resx per view or per model. That's what makes "add a
   language later" cheap: create `SharedResource.{culture}.resx` with the same keys,
   add the culture to `Program.cs`'s `SupportedCultures` list and to the language
   switcher dropdown in `_Layout.cshtml` — nothing else changes.
   - **Language switcher**: a globe-icon dropdown in the top bar posts to
     `LanguageController.SetLanguage`, which sets the standard ASP.NET Core culture
     cookie and redirects back to the exact page the user was on (no lost work, no
     functionality change — it's a pure display-language switch).
   - **Fully localized right now**: the entire sidebar/nav, top bar, user menu, footer,
     and the Dashboard page (hero, all four stat cards, tank telemetry, pricing board,
     recent transactions).
   - **Validation messages**: wired end-to-end via `AddDataAnnotationsLocalization`,
     demonstrated on `LoginViewModel` — `[Required(ErrorMessage = "Validation_Required")]`
     uses that string as a *lookup key* into `SharedResource`, not literal text, so the
     rendered error message is in whatever language the user has selected.
   - **Amharic font**: `Noto Sans Ethiopic` is loaded and applied automatically when the
     Amharic culture is active (Ge'ez script needs its own font — Inter doesn't cover it).
   - **Honest scope note**: forms/tables beyond the Dashboard and Login still show
     English labels — the localization *framework* is fully wired and proven working,
     but retrofitting `@Localizer["..."]` calls (and adding the corresponding resx keys)
     onto every one of the ~40 other views is mechanical, repetitive work I didn't do for
     all of them in this pass. The pattern to extend it is exactly what Dashboard/Login
     already demonstrate. The Amharic translations themselves are a solid first pass, not
     a professionally reviewed translation — have a native speaker check them before
     shipping to real Amharic-speaking users.

2. **Enhanced Sidebar Navigation** — replaced the flat top-nav with a proper nested
   sidebar, built as data rather than hand-written markup:
   - `Navigation/NavItem.cs` — a plain node (label key, icon, controller/action, allowed
     roles, children) with **no depth limit**. `Navigation/MenuBuilder.cs` defines the
     current tree (Dashboard; Operations → POS/History/Vehicles/Overrides; Station
     Management → Stations/Prices/Inventory; Billing & Reports; Administration →
     Admin Registration/Thresholds/Receipts/Audit) and filters it per-user: a leaf is
     visible if the user has one of its roles, a parent is visible automatically once at
     least one child survives — so adding a new module is one new `NavItem` in
     `MenuBuilder`, not a new `@if` block scattered through a Razor file.
   - `_Layout.cshtml` renders that tree with a recursive method (`RenderNav`), so a 3rd
     or 4th nesting level "just works" with zero template changes — satisfying "support
     unlimited nested menu levels for future modules" for real, not just for the two
     levels currently in use.
   - **Active-page highlighting + auto-expand**: `MenuBuilder.IsActive`/`ContainsActive`
     compare the current controller/action against the tree; a parent group renders
     already expanded (`collapse show`) if the active page lives anywhere inside it, so
     you never land on a page with its own section collapsed.
   - **Expand/collapse animation**: uses Bootstrap 5's built-in `.collapse`/`.collapsing`
     mechanism (already loaded) rather than a bespoke JS animation — smooth by default,
     one less thing to maintain. A CSS rule rotates the chevron icon based on
     `aria-expanded`.
   - **Mobile-responsive**: below 992px the sidebar becomes an off-canvas panel
     (`position: fixed`, slides in via `transform`) toggled by a hamburger button that
     appears in the top bar, with a click-to-dismiss backdrop and auto-close on
     navigation (`wwwroot/js/site.js`).

## Redesigned login page & customizable background

- **Standalone dark auth layout** (`Views/Shared/_AuthLayout.cshtml` + `wwwroot/css/auth.css`)
  — the login page no longer inherits the app's light sidebar chrome (there's nothing to
  show a sidebar for pre-authentication anyway). It's a full-screen dark card — logo
  badge, brand title/subtitle, icon-prefixed email/password fields, a password
  show/hide toggle, Remember Me, a gradient Sign In button, and a language switcher —
  floating over a dimmed background photo.
- **Customizable background, for real** — `LoginAppearanceSettings` is a single global
  DB row (`BackgroundImageUrl`, `BrandTitle`, `BrandSubtitle`) with its own management
  screen at **Administration → Login Page Appearance** (Super Admin only). You can
  either paste an image URL or upload a file directly (saved to
  `wwwroot/uploads/branding/`, 8 MB cap, jpg/png/webp only) — no code change or redeploy
  needed to rebrand the login screen.
- **Ships with the gas station photo you provided** as the out-of-the-box default
  (`wwwroot/images/login-bg-default.jpg`) — that's what a fresh install shows before
  anyone touches the appearance settings.

## Station location & Google Maps integration

1. **Capturing location during registration** — `Station` now has `Latitude`/`Longitude`
   alongside the existing `Address`. On the Create/Edit Station forms, an interactive
   map picker (`Views/Stations/_LocationPicker.cshtml`, shared by both) lets you click
   anywhere on the map or drag the marker to set the exact spot — the address field
   fills in automatically via reverse geocoding. There's also a search box (forward
   geocoding: type an address, the map jumps there) and the lat/lng fields remain
   directly editable for manual entry or GPS-device coordinates.
2. **Viewing/tracking a station** — the Station Details page shows a read-only map with
   a pin at the registered location, plus **Get Directions** (opens Google Maps
   turn-by-turn from the visitor's location) and **Open in Google Maps** links — both
   work with just a URL, no API key needed for those two specifically.
3. **Stations Map** (new page, `Stations → Stations Map` in the sidebar) — every visible
   station (respecting the same multi-station data-isolation rules as everywhere else)
   plotted together on one map for fleet-wide operational monitoring, with a click-to-
   view info window per station. Stations missing coordinates are called out separately
   rather than silently omitted.
4. **Available for reporting** — `Latitude`/`Longitude`/`Address` are ordinary columns
   on `Stations`, so any existing or future report/export that joins to Station already
   has access to them; I didn't add coordinate columns to the existing Excel/PDF refill
   reports themselves since none of the current reports are geography-focused, but the
   data is there to add if a specific report needs it.

### Setup: you need your own Google Maps API key

This integration doesn't ship with a key (Google requires a billing-enabled account per
developer — there's no way to bundle a working one). Set it in `appsettings.json`:

```json
"GoogleMaps": { "ApiKey": "YOUR_KEY_HERE" }
```

Enable the **Maps JavaScript API** and **Geocoding API** for that key in the Google
Cloud Console. Until a key is set, every map location gracefully falls back to a
"configure GoogleMaps:ApiKey" notice with plain manual lat/lng entry still available —
it never shows a broken/blank map.

### Station location schema

`Latitude`/`Longitude` on `Stations` (precision 9, scale 6) are included in the tracked
migration chain. Preserve existing migration history and add only forward migrations.

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- PostgreSQL 14+ running locally (or update the connection string to point elsewhere)
- (Optional) `dotnet-ef` global tool: `dotnet tool install --global dotnet-ef`

## First-time setup

1. **Restore packages**
   ```bash
   cd GasStationSystem
   dotnet restore
   ```

2. **Configure the database connection**
   Edit `appsettings.Development.json` (or `appsettings.json`) and set your PostgreSQL
   credentials:
   ```json
   "ConnectionStrings": {
     "DefaultConnection": "Host=localhost;Port=5432;Database=gasstationdb_dev;Username=postgres;Password=YOUR_PASSWORD"
   }
   ```

3. **Apply the tracked migrations** — the checked-in migration chain is applied
   automatically on startup. Do not create a second `InitialCreate` migration or delete
   existing migrations.

4. **Run the app** — migrations are applied automatically on startup
   (`DbInitializer.SeedAsync` calls `db.Database.MigrateAsync()`), and a Super Administrator
   account plus baseline fuel types are seeded:
   ```bash
   dotnet run
   ```
   Configure `SeedAdmin:Email` and a unique, Identity-policy-compliant `SeedAdmin:Password`
   before first run. For local development, store it in user secrets with
   `dotnet user-secrets set "SeedAdmin:Password" "<your-strong-password>"`; do not commit
   the secret or use a sample/default password in production.

5. Browse to `https://localhost:5101` (or whatever port `dotnet run` reports).

## Recommended next steps

1. Log in as the seeded admin and use **Stations** to create a station, add tanks
   (assign a fuel type + capacity), then add pumps pointing at those tanks.
2. Use **Vehicles → Register Vehicle** to add a test vehicle.
3. Use **Fuel POS → Fuel Sale** to look up the plate and record a sale — try it twice in a
   row to see the 72-hour block trigger, then walk through the override request/approval flow.
4. Create additional users and assign roles (a `UsersController` isn't scaffolded yet —
   for now, create Identity users via a quick console seed or extend `DbInitializer`,
   then assign roles with `UserManager.AddToRoleAsync`).

## Project structure

```
GasStationSystem/
  Controllers/       MVC controllers (one per module)
  Models/            EF Core entities
  ViewModels/         Screen-specific view models
  Data/              ApplicationDbContext + DbInitializer (seeding)
  Services/          Business logic layer (restriction engine, audit, notifications)
  Hubs/              SignalR hub for real-time notifications
  Views/             Razor views, organized by controller
  wwwroot/           CSS/JS (Bootstrap 5, Chart.js, SignalR client via CDN)
  Program.cs         App startup: DI, Identity, EF Core, SignalR wiring
  appsettings.json   Configuration (connection string, seed admin credentials)
```

## Vehicle management permissions and registration validation

Station Operators can view all registered vehicles and register new vehicles, but cannot
edit or update existing records, delete vehicles, or change their active/disabled status.
These restrictions are enforced by both the MVC controller and the vehicle-management
service; hiding the edit/status controls is only the user-interface layer. The Super
Administrator retains the existing edit and disable controls. Vehicle registration via
either the registry form or the Fuel Sale quick-registration form requires a positive
maximum fuel limit; missing, malformed, zero, negative, or unsupported values are rejected
before persistence with the same clear validation message. Existing category and refill
restriction rules remain in force.

## Notes on the sandbox this was built in

This project was hand-scaffolded in an environment without the .NET SDK or PostgreSQL
installed, so **none of this code has been compiled or run yet**. Review it as a strong
structural starting point rather than a tested build — run `dotnet build` locally first
and fix any typos/reference issues before relying on it.

## Trade Office override workflow + UI theme update

**Override requests (Trade Office Controller → Super Admin)**
- Sidebar section **Override Requests**: *Override Request* (new), *My Override Requests*, *Override Approvals* (Super Admin only, with pending badge), *Override History*.
- Statuses: Draft, Pending Approval, Approved, Rejected, Cancelled. Unique reference numbers, justification, supporting documents, stamped authorization PDF on approval and audit logging were already in place and are unchanged. Only the Super Admin can approve/reject, and never their own request (enforced in `RefillRestrictionService.ReviewOverrideAsync`).
- **New:** personal notification inbox (`/Notifications`) with a top-bar bell and unread badge, so the controller sees the Super Admin's decision and remarks even if offline. Role-targeted alerts are now stored per recipient.
- **Fixed:** `NotificationHub` now adds each connection to the groups of the user's real roles on connect (the old client-callable `JoinRoleGroup` was never invoked and would have let any user join any role group).
- **Improved:** *My Override Requests* shows station names, status filter chips and highlighted Super Admin remarks.

**Theme**
- `wwwroot/css/site.css` is now a single consolidated theme (the previous stacked layers were removed). `typography.css` no longer overrides sidebar styles. `auth.css` uses the same palette.
- Sidebar: charcoal panel, colour-coded full-width section buttons (orange first, blue standard, slate for Administration), `<`/`v` chevrons, independent scrolling, desktop collapse (remembered), off-canvas on tablet/mobile. Section colour is set per item via `NavItem.Tone` in `Navigation/MenuBuilder.cs`.
- No database migration is required for these changes.

## Central confirmation popups

One reusable component (`wwwroot/js/confirm-dialog.js` + `wwwroot/css/confirm-dialog.css`, loaded by both
layouts) confirms every important action. **Views contain no popup code.**

- **Automatic:** every `method="post"` form is intercepted; the dialog is chosen from the action name
  (Delete, Approve, Reject, Cancel, ToggleActive/Disable/Enable, Submit(Draft), Create/Register/Add, Save/Edit/Update,
  ResetPassword, MarkReviewed, Generate, Logout, POS sale = Confirm payment). Login, search, language switch,
  draft preview and inbox read-marks are intentionally not prompted.
- **Per-view customization** via `data-confirm-*` attributes on the form, submit button or an ancestor (e.g. `<tr>`):
  `data-confirm="delete|approve|…|off"`, `-subject`, `-subject-from`, `-detail`, `-detail-from`, `-message` (supports `{subject}`),
  `-title`, `-button`, `-cancel`, `-note`, `-tone`, `-icon`. Add new presets in one place (`PRESETS` in the JS).
- **Safety:** nothing is sent until the user confirms; Cancel/Esc/backdrop send nothing; validation runs first (jQuery
  Unobtrusive and native); the confirmed re-submit keeps the original submit button (`formaction`, name/value);
  forms lock against double submits and show a spinner; server-side `[Authorize]`, anti-forgery and validation are untouched.
- **Feedback:** `TempData["Success"|"Error"]` now render as toast notifications (`_FlashMessages.cshtml`), with a
  `<noscript>` fallback; server validation failures also raise an error toast.
- **Programmatic:** `AppConfirm.show({preset:'delete', subject:'…'}).then(ok => …)`, `AppConfirm.toast({type:'success', message:'…'})`.
- Replaced the four native `confirm()` prompts (Users, Stations, VMV deletes) with the same dialog.

## Fix: "New Override Request" could not be submitted

**Root causes (each reproduced before fixing; see `Tests/OverrideSubmission`)**

1. **Browser-side validation blocked every submit.** `Reason` is a `<select>`, but the view model gave it
   `[StringLength(500, MinimumLength = 3)]`. jQuery Validate 1.19.5 measures a `<select>` by its number of *selected
   options* (always 1), so `1 < 3` failed for every valid choice and no request was ever sent. Now `[Required][MaxLength(500)]`
   on the client and a whitelist check against the offered reasons on the server.
2. **Database schema drift.** `OverrideRequests` was missing `RestrictionStartedAt` / `RestrictionEndsAt` (no migration ever
   added them to that table), so PostgreSQL raised `42703 column does not exist` on the INSERT and on the My Requests /
   Super Admin queries. New idempotent migration `20261114090000_FixOverrideRequestSchemaAndSubmissionToken`
   (applied automatically at startup; existing rows are kept).
3. **Duplicates and partial saves.** The reference number was created in two saves, files and submit were separate steps, a
   failed retry re-rendered a stale hidden `OverrideRequestId`, and nothing recognised a repeated POST. Save/Submit now run
   as one transaction (create or update → attachments → submit), are idempotent through a one-time form token
   (`OverrideRequests.SubmissionToken`, unique), and uploaded files are removed if any step fails.
4. **Silent failures.** A wrong station or a double submit produced a blank 403. Business-rule problems now show a message
   on the form; the mandatory station stamp is checked *before* anything is written.
5. **Station select outside the `<form>`** (linked via `form=`) was never checked by jQuery Validate; it is now inside the form.

Also: `OverrideRequestViewModel` server-only properties are `[BindNever][ValidateNever]` (a client could previously post
values into them, including a whole attachment entity); the button is labelled **Submit Override Request**; limits text now
says 5 files per upload / 10 per request; an empty `.validation-summary-valid` box no longer renders.

**Prerequisites for the happy path:** an active *station* override stamp for the station (to submit), and an active *Trade
Office* stamp (for the Super Admin to approve or reject). Without them the user now gets a clear message instead of a failure.


## Mobile User Controller Management and API

**Super Admin UI:** open **Administration → Mobile User Management** to create and edit mobile-only Identity accounts; set full name, username, email, phone, one active assigned station, an operational role (Operator or Station Manager), and explicit mobile permissions. The dashboard shows total/active/inactive users, accounts per station, role, permissions, status and last mobile login. The same screen supports activation/deactivation, Identity-policy password resets, and revoking all sessions. User creation, edits, password resets, session revocations and status changes are written to the audit log. Mobile accounts cannot use the browser cookie-login form.

**Bearer authentication:** `POST /api/mobile/auth/login` accepts JSON `{ "identifier": "username-or-email", "password": "..." }` and returns an opaque bearer access token with an expiry (30 minutes by default; configurable using `MobileAuth:AccessTokenMinutes`, clamped between 5 minutes and 24 hours). Send subsequent API requests with `Authorization: Bearer <accessToken>`. Only a SHA-256 token digest is stored in PostgreSQL. The server validates the active account and non-expired/non-revoked session on every request and reloads the account's current station, Identity roles and mobile permission grants, so changes take effect immediately. Login uses Identity's password policy and lockout behavior. `POST /api/mobile/auth/logout` revokes the current session; `GET /api/mobile/auth/me` returns the current account, assigned station, roles and granted capabilities; `POST /api/mobile/auth/change-password` changes the Identity password and revokes all sessions. There is no refresh-token endpoint; the client must sign in again after expiry.

**Station-scoped APIs and required grants:**

| Capability key | Example routes |
| --- | --- |
| `Vehicles.View` | `GET /api/mobile/vehicles`, `GET /api/mobile/vehicles/{id}` |
| `Vehicles.Register` | `POST /api/mobile/vehicles` |
| `Transactions.View` | `GET /api/mobile/transactions?take=50` |
| `Fuel.Dispense` | `POST /api/mobile/fuel/dispense` |
| `Invoices.Manage` | `GET /api/mobile/invoices?take=50`, `GET /api/mobile/invoices/{id}`; dispensing generates the invoice |
| `Dashboard.View` | `GET /api/mobile/dashboard` |
| `Reports.View` | `GET /api/mobile/reports/summary?fromUtc=...&toUtc=...` (maximum 93 days) |

Every data endpoint enforces its capability on the backend and limits the operation/query to the account's active assigned station; the API does not accept a client-selected station ID. Fuel dispensing uses the existing eligibility/restriction, pump/tank, threshold, station price, versioned service-fee/tax, invoice and audit services. Vehicle registration validates a positive maximum fuel limit and records the station of registration. Account deactivation or permission, role or station changes revoke outstanding sessions; the authorization handler also reads the current user and grants at every request.

The provided project archive contains the ASP.NET backend and API, not a separate Android/iOS application source tree. A mobile client should call these routes over HTTPS and keep access tokens in its platform's secure credential store.
#   f e u l m o n i t o r  
 