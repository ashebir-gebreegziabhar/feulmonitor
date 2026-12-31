using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using GasStationSystem.Models;
namespace GasStationSystem.ViewModels;
public record StationOption(int Id, string Name);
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
