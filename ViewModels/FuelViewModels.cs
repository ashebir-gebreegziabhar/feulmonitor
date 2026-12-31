using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using System.ComponentModel.DataAnnotations;
using GasStationSystem.Models;
using Microsoft.AspNetCore.Http;

namespace GasStationSystem.ViewModels;

public class PlateSearchViewModel
{
    [Required(ErrorMessage = "Enter a plate number to search.")]
    [Display(Name = "Plate Number")]
    public string PlateNumber { get; set; } = string.Empty;
}

// Shown after a plate search: eligibility result + form to record the sale if allowed.
public class FuelSaleViewModel
{
    public string PlateNumber { get; set; } = string.Empty;

    public bool IsAllowed { get; set; }
    public string EligibilityMessage { get; set; } = string.Empty;

    public int? VehicleId { get; set; }
    public string? OwnerName { get; set; }
    public string? VehicleTypeDisplay { get; set; }
    public decimal MaximumFuelLimit { get; set; }

    // Populated only when blocked, so the operator can jump straight to an override request.
    public int? PendingOverrideRequestId { get; set; }

    [Display(Name = "Station")]
    public int StationId { get; set; }
    public List<StationOption> Stations { get; set; } = new();

    [Display(Name = "Despensor")]
    public int PumpId { get; set; }
    public List<PumpOption> Pumps { get; set; } = new();

    [Display(Name = "Fuel Type")]
    public int FuelTypeId { get; set; }
    public List<FuelTypeOption> FuelTypes { get; set; } = new();

    [Range(0.01, double.MaxValue, ErrorMessage = "Enter a quantity greater than 0.")]
    [Display(Name = "Quantity")]
    public decimal Quantity { get; set; }

    public decimal UnitPrice { get; set; }
    public List<ConfiguredPaymentMethod> PaymentMethods { get; set; } = new();
    public decimal ServiceChargePerLiter { get; set; }
    public decimal TaxPerLiter { get; set; }

    // Billing System fields
    [Display(Name = "Customer Name")]
    public string? CustomerName { get; set; }

    [Display(Name = "Payment Method")]
    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Cash; // legacy invoice compatibility
    [Range(1, int.MaxValue)] public int ConfiguredPaymentMethodId { get; set; }
    [StringLength(150)] public string? PaymentReference { get; set; }
    [StringLength(500)] public string? PaymentRemarks { get; set; }

    [Display(Name = "Discount")]
    [Range(0, double.MaxValue)]
    public decimal DiscountAmount { get; set; }
}

public record StationOption(int Id, string Name);
public record PumpOption(int Id, string Code);
public record FuelTypeOption(int Id, string Name, decimal PricePerUnit);

public class OverrideRequestViewModel
{
    // ---- Posted by the form ------------------------------------------------------------------------------
    public int? OverrideRequestId { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "The vehicle could not be identified. Search for the vehicle again.")]
    public int VehicleId { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Select the relevant station.")]
    [Display(Name = "Relevant station")]
    public int StationId { get; set; }

    // Identifies one rendering of the form. The server stores it with the request it creates so that a repeated
    // POST (double click, network retry, back-button resubmit) returns the existing request instead of a duplicate.
    public Guid SubmissionToken { get; set; }

    public string? RequestReferenceNumber { get; set; }

    // The reason is chosen from a <select>. Do NOT use [StringLength(MinimumLength = ...)] here: jQuery Validate
    // measures a <select> by its number of SELECTED OPTIONS (always 1), so a minimum length of 3 failed in the
    // browser for every valid choice and the form could never be submitted. The controller checks the value
    // against ReasonOptions on the server instead.
    [Required(ErrorMessage = "Please state the reason for this override.")]
    [MaxLength(500, ErrorMessage = "The reason must be 500 characters or fewer.")]
    [Display(Name = "Reason for Override")]
    public string Reason { get; set; } = string.Empty;

    [Required(ErrorMessage = "Enter the detailed justification for this override.")]
    [StringLength(5000, MinimumLength = 10, ErrorMessage = "The justification must be between 10 and 5,000 characters.")]
    [Display(Name = "Detailed justification")]
    public string DetailedJustification { get; set; } = string.Empty;

    [Range(0.01, 1000000, ErrorMessage = "Requested quantity must be greater than zero.")]
    [Display(Name = "Requested Quantity")]
    public decimal RequestedQuantity { get; set; }

    public List<IFormFile> SupportingDocuments { get; set; } = new();

    // ---- Populated by the server for display only --------------------------------------------------------
    // The form never posts these. [BindNever] stops a client from over-posting values into them (previously a
    // posted "VehicleCategoryName", or even a whole "ExistingAttachments[0]" entity, was bound into the model) and
    // [ValidateNever] keeps them out of validation, so only the fields the user actually fills in are checked.
    [BindNever, ValidateNever] public string PlateNumber { get; set; } = string.Empty;
    [BindNever, ValidateNever] public string VehicleCategoryName { get; set; } = string.Empty;
    [BindNever, ValidateNever] public string FuelTypeName { get; set; } = string.Empty;
    [BindNever, ValidateNever] public DateTime? LastRefillAt { get; set; }
    [BindNever, ValidateNever] public DateTime? RestrictionStartedAt { get; set; }
    [BindNever, ValidateNever] public DateTime? RestrictionEndsAt { get; set; }
    [BindNever, ValidateNever] public List<StationOption> Stations { get; set; } = new();
    [BindNever, ValidateNever] public List<string> ReasonOptions { get; set; } = new() { "Medical emergency", "Government duty", "Operational emergency", "Vehicle replacement", "Other" };
    [BindNever, ValidateNever] public List<OverrideRequestAttachment> ExistingAttachments { get; set; } = new();
}

public class OverrideReviewViewModel
{
    public int OverrideRequestId { get; set; }
    public string RequestReferenceNumber { get; set; } = string.Empty;
    public string StationName { get; set; } = string.Empty;
    public string PlateNumber { get; set; } = string.Empty;
    public string RequestedByName { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public string DetailedJustification { get; set; } = string.Empty;
    public List<OverrideRequestAttachment> Attachments { get; set; } = new();
    public decimal RequestedQuantity { get; set; }
    public DateTime LastRefillDate { get; set; }
    public DateTime RequestedAt { get; set; }
    public string CategoryName { get; set; } = "(unknown)";
    public DateTime? RestrictionStartedAt { get; set; }
    public DateTime? RestrictionEndsAt { get; set; }
    public List<string> RecentRefuelingHistory { get; set; } = new();

    [Display(Name = "Decision comments")]
    [Required, StringLength(500, MinimumLength = 3)]
    public string? ReviewNotes { get; set; }
}

public class DashboardViewModel
{
    public decimal TodaysSalesRevenue { get; set; }
    public decimal TodaysSalesVolume { get; set; }
    public int ActiveStationsCount { get; set; }
    public int TotalStationsCount { get; set; }
    public int PendingOverridesCount { get; set; }
    public int TotalVehiclesServedToday { get; set; }
    public int BlockedVehiclesCount { get; set; }
    public int TotalVehiclesRegistered { get; set; }
    public int RestrictedVehiclesCount { get; set; }
    public int EligibleVehiclesCount { get; set; }
    public int ApprovedOverridesCount { get; set; }
    public int RejectedOverridesCount { get; set; }
    public decimal TotalFuelReceived { get; set; }
    public decimal TotalFuelDispensed { get; set; }
    public decimal TotalFuelRemaining { get; set; }
    public decimal ServiceChargesCollectedInRange { get; set; }
    public decimal TaxesCollectedInRange { get; set; }
    public DateTime FromDate { get; set; }
    public DateTime ToDate { get; set; }
    public int? FilterStationId { get; set; }
    public int? FilterFuelTypeId { get; set; }
    public int? FilterVehicleCategoryId { get; set; }
    public string Period { get; set; } = "custom";
    public List<VehicleCategoryOption> FilterVehicleCategories { get; set; } = new();
    public List<DashboardStationFuelRow> StationFuelRows { get; set; } = new();
    public List<DashboardCategoryCount> CategoryCounts { get; set; } = new();
    public List<StationOption> FilterStations { get; set; } = new();
    public List<FuelTypeOption> FilterFuelTypes { get; set; } = new();

    public List<TankLevelSummary> TankLevels { get; set; } = new();
    public List<FuelTransaction> RecentTransactions { get; set; } = new();
    public List<DashboardPriceRow> FuelPrices { get; set; } = new();
    public int PricingStationCount { get; set; }

    // Chart data — daily sales for the last 7 days (Module 12 charts).
    public List<string> ChartLabels { get; set; } = new();
    public List<decimal> ChartRevenue { get; set; } = new();
}

public record TankLevelSummary(string StationName, string TankCode, string FuelType, decimal CurrentLevel, decimal Capacity, bool IsLow, bool IsCritical);

public record DashboardPriceRow(string FuelTypeName, decimal Price);

public record DashboardStationFuelRow(string StationName, string FuelTypeName, decimal Received, decimal Dispensed, decimal Remaining, int Transactions);
public record DashboardCategoryCount(string CategoryName, int Vehicles);
public record VehicleCategoryOption(int Id, string Name);
