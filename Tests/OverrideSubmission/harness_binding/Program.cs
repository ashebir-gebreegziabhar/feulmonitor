using GasStationSystem.ViewModels;
using Microsoft.AspNetCore.Mvc;
var builder = WebApplication.CreateBuilder(args);
// Same MVC registration as the real Program.cs (no suppression of implicit [Required]).
builder.Services.AddControllersWithViews();
var app = builder.Build();
app.MapControllers();
app.Run("http://127.0.0.1:5099");

public class BindController : ControllerBase
{
    private object Report(object model)
    {
        var errors = ModelState.Where(kv => kv.Value!.Errors.Count > 0).ToDictionary(kv => kv.Key, kv => kv.Value!.Errors.Select(e => e.ErrorMessage).ToArray());
        return new { valid = ModelState.IsValid, errors, model };
    }
    [HttpPost("/after")]  public IActionResult After([FromForm] OverrideRequestViewModel m) => Ok(Report(new { m.VehicleId, m.StationId, m.Reason, m.RequestedQuantity, m.SubmissionToken, files = m.SupportingDocuments.Select(f => f.FileName + ":" + f.Length), m.VehicleCategoryName, m.PlateNumber, stations = m.Stations.Count, existing = m.ExistingAttachments.Count }));
}
