using GasStationSystem.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace GasStationSystem.Data;

// Runs on startup: applies migrations, seeds roles, one Super Administrator account,
// and baseline lookup data (fuel types) so the app is usable immediately after first run.
public static class DbInitializer
{
    public static async Task SeedAsync(IServiceProvider services)
    {
        var db = services.GetRequiredService<ApplicationDbContext>();
        await db.Database.MigrateAsync();

        var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var role in Roles.All)
        {
            if (!await roleManager.RoleExistsAsync(role))
            {
                await roleManager.CreateAsync(new IdentityRole(role));
            }
        }

        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
        var configuration = services.GetRequiredService<IConfiguration>();

        var adminEmail = configuration["SeedAdmin:Email"] ?? "admin@gasstation.local";
        var adminPassword = configuration["SeedAdmin:Password"];

        // Seed credentials create a missing account only; never reset an existing
        // administrator's password automatically on every application startup.
        var admin = await userManager.FindByEmailAsync(adminEmail);
        if (admin is null)
        {
            if (string.IsNullOrWhiteSpace(adminPassword))
                throw new InvalidOperationException("Set SeedAdmin:Password in configuration before creating the initial administrator account.");

            var newAdmin = new ApplicationUser
            {
                UserName = adminEmail,
                Email = adminEmail,
                FullName = "System Administrator",
                EmailConfirmed = true,
                IsActive = true
            };

            var result = await userManager.CreateAsync(newAdmin, adminPassword);
            if (!result.Succeeded)
                throw new InvalidOperationException("Could not create the configured seed administrator. Check SeedAdmin:Password against the configured Identity password policy. " + string.Join("; ", result.Errors.Select(e => $"{e.Code}: {e.Description}")));

            var roleResult = await userManager.AddToRoleAsync(newAdmin, Roles.SuperAdministrator);
            if (!roleResult.Succeeded)
                throw new InvalidOperationException("Could not assign the configured seed administrator the SuperAdministrator role. " + string.Join("; ", roleResult.Errors.Select(e => $"{e.Code}: {e.Description}")));
        }
        else if (!await userManager.IsInRoleAsync(admin, Roles.SuperAdministrator))
        {
            var roleResult = await userManager.AddToRoleAsync(admin, Roles.SuperAdministrator);
            if (!roleResult.Succeeded)
                throw new InvalidOperationException("Could not assign the configured seed administrator the SuperAdministrator role. " + string.Join("; ", roleResult.Errors.Select(e => $"{e.Code}: {e.Description}")));
        }

        if (!db.FuelTypes.Any())
        {
            db.FuelTypes.AddRange(
                new FuelType { Name = "Petrol", Unit = "Liters", PricePerUnit = 1.20m },
                new FuelType { Name = "Diesel", Unit = "Liters", PricePerUnit = 1.10m },
                new FuelType { Name = "Premium Petrol", Unit = "Liters", PricePerUnit = 1.45m },
                new FuelType { Name = "Kerosene", Unit = "Liters", PricePerUnit = 0.95m }
            );
            await db.SaveChangesAsync();
        }

        if (!db.ConfiguredPaymentMethods.Any())
        {
            db.ConfiguredPaymentMethods.AddRange(new[] { "CBE", "Telebirr", "Cash", "Cashap", "Awash Bank", "Abay Bank", "Wegagen Bank", "Lion Bank", "Zemen Bank", "Bunna Bank", "Other" }.Select(n => new ConfiguredPaymentMethod { Name=n, Category=n=="Cash"?"Cash":n=="Telebirr"?"Mobile":n=="Other"?"Other":"Bank", RequiresReference=n!="Cash" }));
            await db.SaveChangesAsync();
        }
        if (!db.VehicleCategories.Any())
        {
            db.VehicleCategories.AddRange(
                new VehicleCategory { Name = "Truck", RestrictionDurationHours = 24, IsSystemCategory = true },
                new VehicleCategory { Name = "House Automobile / Private Vehicle", RestrictionDurationHours = 336, IsSystemCategory = true },
                new VehicleCategory { Name = "Government Vehicle", RestrictionDurationHours = 72, IsSystemCategory = true },
                new VehicleCategory { Name = "Other", RestrictionDurationHours = 24, IsSystemCategory = true });
            await db.SaveChangesAsync();
        }

    }
}
