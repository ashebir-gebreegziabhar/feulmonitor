using System.Globalization;
using GasStationSystem;
using GasStationSystem.Data;
using GasStationSystem.Hubs;
using GasStationSystem.Models;
using GasStationSystem.Services;
using GasStationSystem.Services.Interfaces;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Localization;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

// ---- PostgreSQL / EF Core ----
builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));

// ---- Multi-Language Support ----
// A single shared resx pair (Resources/SharedResource.resx = English default,
// SharedResource.am.resx = Amharic) is the whole translation dictionary — see the
// comment on GasStationSystem.SharedResource for how to add a new language.
builder.Services.AddLocalization(options => options.ResourcesPath = "Resources");

builder.Services.Configure<RequestLocalizationOptions>(options =>
{
    var supportedCultures = new List<CultureInfo>
    {
        new("en-US"), // default / fallback (SharedResource.resx)
        new("am")     // Amharic (SharedResource.am.resx)
    };

    options.DefaultRequestCulture = new RequestCulture("en-US");
    options.SupportedCultures = supportedCultures;
    options.SupportedUICultures = supportedCultures;

    // Language selector writes this cookie (see LanguageController.SetLanguage);
    // query-string and Accept-Language header are also honored as fallbacks.
    options.RequestCultureProviders = new List<IRequestCultureProvider>
    {
        new CookieRequestCultureProvider { CookieName = CookieRequestCultureProvider.DefaultCookieName },
        new QueryStringRequestCultureProvider(),
        new AcceptLanguageHeaderRequestCultureProvider()
    };
});

// ---- ASP.NET Core Identity (Module 1 + role-based auth for Module 2) ----
builder.Services.AddIdentity<ApplicationUser, IdentityRole>(options =>
    {
        options.Password.RequiredLength = 8;
        options.Password.RequireNonAlphanumeric = false;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        options.SignIn.RequireConfirmedAccount = false;
        // Unique usernames are enforced by Identity by default; this adds unique emails too
        // (Admin Registration & Management: "validate unique usernames and email addresses").
        options.User.RequireUniqueEmail = true;
    })
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddDefaultTokenProviders();

builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Account/Login";
    options.AccessDeniedPath = "/Account/AccessDenied";
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = true;
});
builder.Services.AddAuthentication()
    .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, MobileBearerHandler>(MobileBearerDefaults.Scheme, _ => { });
builder.Services.AddAuthorization(options =>
{
    foreach (var permission in MobilePermissionKeys.All)
    {
        var requiredPermission = permission;
        options.AddPolicy(MobilePermissionPolicies.For(requiredPermission), policy =>
        {
            policy.AddAuthenticationSchemes(MobileBearerDefaults.Scheme);
            policy.RequireAuthenticatedUser();
            policy.RequireClaim(MobileBearerDefaults.PermissionClaim, requiredPermission);
            policy.RequireClaim("mobile_user", "true");
        });
    }
});

// ---- MVC + SignalR ----
builder.Services.AddControllersWithViews()
    .AddViewLocalization()
    .AddDataAnnotationsLocalization(options =>
    {
        // Every ViewModel resolves its [Required]/[EmailAddress]/etc. messages from the
        // same SharedResource dictionary instead of needing one resx file per model.
        options.DataAnnotationLocalizerProvider = (type, factory) => factory.Create(typeof(SharedResource));
    });
builder.Services.AddSignalR();

// ---- Application services (Business Logic Layer) ----
builder.Services.AddScoped<IRefillRestrictionService, RefillRestrictionService>();
builder.Services.AddScoped<IAuditService, AuditService>();
builder.Services.AddScoped<INotificationService, NotificationService>();
builder.Services.AddScoped<IStationPriceService, StationPriceService>();
builder.Services.AddScoped<IStationFinancialRuleService, StationFinancialRuleService>();
builder.Services.AddScoped<IRefillThresholdService, RefillThresholdService>();
builder.Services.AddScoped<IStationScopeService, StationScopeService>();
builder.Services.AddScoped<IReportService, ReportService>();
builder.Services.AddScoped<IVehicleManagementService, VehicleManagementService>();
builder.Services.AddScoped<IMobileAccessTokenService, MobileAccessTokenService>();
builder.Services.AddScoped<IBillingService, BillingService>();
builder.Services.AddScoped<IReceiptSettingsService, ReceiptSettingsService>();
builder.Services.AddScoped<ILoginAppearanceService, LoginAppearanceService>();
builder.Services.AddScoped<IInvoiceDocumentService, InvoiceDocumentService>();
builder.Services.AddScoped<IOverrideDocumentService, OverrideDocumentService>();
builder.Services.AddScoped<IOverrideAttachmentService, OverrideAttachmentService>();

// ---- QuestPDF license (Community license is free for this use case) ----
QuestPDF.Settings.License = LicenseType.Community;

var app = builder.Build();

// Register bundled Inter font files before any PDF document is rendered.
var interFontDirectory = Path.Combine(app.Environment.WebRootPath ?? app.Environment.ContentRootPath, "fonts");
if (Directory.Exists(interFontDirectory))
{
    foreach (var fontFile in Directory.EnumerateFiles(interFontDirectory, "*.ttf", SearchOption.AllDirectories))
    {
        using var fontStream = File.OpenRead(fontFile);
        QuestPDF.Drawing.FontManager.RegisterFont(fontStream);
    }
}

// ---- Seed database: migrations, roles, admin user, lookup data ----
using (var scope = app.Services.CreateScope())
{
    await DbInitializer.SeedAsync(scope.ServiceProvider);
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

//app.UseHttpsRedirection();
app.UseStaticFiles();

var localizationOptions = app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<RequestLocalizationOptions>>().Value;
app.UseRequestLocalization(localizationOptions);

app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Account}/{action=Login}/{id?}");
app.MapControllers();

app.MapHub<NotificationHub>("/hubs/notifications");

app.Run();
