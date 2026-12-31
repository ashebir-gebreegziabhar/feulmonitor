# TODO

## Trade Office override workflow — complete

- [x] Trade Office Controllers can create, edit, submit, and view authorized override requests for registered vehicles; requests carry a unique reference, station/vehicle/registration/restriction details, reason, detailed justification, and supporting uploads where applicable.
- [x] Support Draft, Pending Approval, Approved, Rejected, and Cancelled; show decision remarks and notify requesters after decisions; audit submissions, modifications, approvals, rejections, and related request changes.
- [x] Keep approval and rejection exclusive to Super Admin; prevent requesters from approving their own requests; produce approved authorization documents with their reference and applicable station and Trade Office stamps.

## Sidebar and application theme — complete

- [x] Match the supplied reference's sidebar hierarchy, spacing, colors, icons, indicators, active/hover states, expandable groups, independent scrolling, and responsive desktop/tablet/mobile behavior.
- [x] Apply consistent styling to dashboard, navigation/topbar, tables, forms, inputs, dropdowns, buttons/action menus, summary cards, reports/charts, modal dialogs, notifications/alerts, and authentication pages.
- [x] Preserve routes, role-filtered navigation, business logic, database relationships, authentication, ASP.NET Core MVC/C#, and existing functionality.

## Station Operator vehicle permissions — complete

- [x] Allow Station Operators to view all registered vehicles.
- [x] Allow Station Operators to register new vehicles.
- [x] Deny Station Operators permission to edit or update existing registered vehicle information; hide Edit and Update options from their interface.
- [x] Deny Station Operators permission to delete registered vehicles; no vehicle delete route is exposed.
- [x] Prevent Station Operators from activating, deactivating, or disabling registered vehicles.
- [x] Ensure restrictions apply to all existing vehicle-management routes and screens; no separate vehicle-details route exists in the uploaded project.
- [x] Enforce permissions at the backend controller and service levels, not only by hiding controls.
- [x] Preserve Super Admin's existing permissions and other authorized roles' existing vehicle management permissions.

## Maximum Fuel Limit during vehicle registration — complete

- [x] Require numeric Maximum Fuel Limit greater than 0 liters; reject zero, negative, missing, unparseable, and values outside database precision.
- [x] Display: “Vehicle registration is not allowed because the Maximum Fuel Limit must be greater than 0 liters.”
- [x] Validate on the frontend, backend, and business-service layer; do not save invalid registrations to PostgreSQL.
- [x] Apply the rule to every Station Operator registration method: Vehicle Registry and Fuel Sale quick registration.
- [x] Preserve existing vehicle-category and fuel-restriction rules.

## Mobile User Registration and Account Management — complete

- [x] Create mobile application user accounts.
- [x] Register the user's full name, username, email, phone number, and other required information.
- [x] Assign the user to a specific station and assign an appropriate role and permissions.
- [x] Activate or deactivate mobile user accounts.
- [x] Reset passwords and manage account access.

## Mobile User Roles, Permissions, and Data Scope — complete

- [x] Allow the Super Admin to configure mobile user roles and permissions according to operational responsibilities.
- [x] Support permissions to view registered vehicles, register new vehicles, view fuel transactions, dispense fuel, generate and view invoices, view station-specific dashboards, and view permitted reports.
- [x] Ensure mobile users can access only the stations, data, and operations assigned to their accounts.
- [x] Return the current Identity role and explicit mobile permissions to the client; role checks and mobile grants are enforced server-side.
- [x] Reflect Super Admin changes to mobile-user permissions on subsequent authorized mobile API requests.

## Mobile Authentication, API, and Monitoring — complete

- [x] Integrate mobile user accounts with the existing ASP.NET Core backend and PostgreSQL database; document the API contract for a mobile client.
- [x] Provide secure API endpoints for mobile authentication, authorization, profile/password management, and station-scoped mobile operations.
- [x] Support secure login, logout, token expiration, and password management.
- [x] Provide an administration dashboard showing total, active, and inactive mobile users; users assigned to each station; user roles and permissions; last login information; and account status.
- [x] Maintain audit logs for mobile account creation, updates, activation, deactivation, and permission changes.

## Role-based security and compatibility — complete

- [x] Ensure all vehicle permissions and positive Maximum Fuel Limit validation are enforced server-side.
- [x] Ensure mobile accounts access only authorized modules and their assigned station data, and that backend APIs enforce mobile permissions consistently.
- [x] Keep Super Admin in control of mobile user accounts, roles, and permissions; validate all sensitive operations on the server.
- [x] Preserve existing ASP.NET Core MVC, C#, EF Core, PostgreSQL, mobile integration architecture, database records/relationships, authentication, and business logic; add migrations only where necessary.
- [x] Do not migrate the existing web project to React, Node.js, PHP, Python, or another backend framework.
- [x] Retain existing system functionality.


## Verification status

- [x] Static checks passed for JSON/csproj validity, authentication and API routes, station scoping, positive-fuel validation, migration/snapshot alignment, startup wiring, and Razor form bindings; `node --check` passed for the existing application script.
- [x] Updated archive integrity and credential/runtime-data exclusions verified.
- [ ] Full `dotnet build` and database-backed migration/API tests remain to be run in a .NET 10 + PostgreSQL environment; the sandbox has no .NET SDK or database service installed.
