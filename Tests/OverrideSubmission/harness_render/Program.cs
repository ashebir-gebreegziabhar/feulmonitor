using GasStationSystem.ViewModels;
using Microsoft.AspNetCore.Mvc;
var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllersWithViews();
var app = builder.Build();
app.MapControllers();
app.Run("http://127.0.0.1:5098");

public class OverrideController : Controller
{
    OverrideRequestViewModel Fill(OverrideRequestViewModel m)
    {
        m.PlateNumber = "AA 2-45678"; m.VehicleCategoryName = "Taxi"; m.FuelTypeName = "Diesel";
        m.Stations = new() { new(1, "Legehida Station"), new(2, "Bole Station") };
        if (m.StationId <= 0) m.StationId = 2;
        if (m.SubmissionToken == Guid.Empty) { m.SubmissionToken = Guid.NewGuid(); ModelState.Remove(nameof(m.SubmissionToken)); }
        return m;
    }
    [HttpGet("/Override/Request")] public IActionResult Request(int vehicleId) => View(Fill(new OverrideRequestViewModel { VehicleId = vehicleId }));
    // OLD controller behaviour: a failure after a draft was created assigns the new id to the model and re-renders.
    [HttpPost("/old")] public IActionResult Old(OverrideRequestViewModel m) { ModelState.AddModelError("", "Station stamp missing"); m.OverrideRequestId = 123; m.RequestReferenceNumber = "REQ-00000123"; return View("Request", Fill(m)); }
    // NEW behaviour: failures re-render the SAME posted form (nothing was persisted), keeping the same token.
    [HttpPost("/new")] public IActionResult New(OverrideRequestViewModel m) { ModelState.AddModelError("", "Station stamp missing"); return View("Request", Fill(m)); }
    // stubs so asp-action / Url.Action resolve
    [HttpGet("/Override/MyRequests")] public IActionResult MyRequests() => Content("list");
    [HttpPost("/Override/SaveDraft")] public IActionResult SaveDraft() => Content("save");
    [HttpPost("/Override/SubmitDraft")] public IActionResult SubmitDraft() => Content("submit");
    [HttpPost("/Override/RemoveAttachment")] public IActionResult RemoveAttachment(int id) => Content("rm");
    [HttpGet("/Override/DownloadAttachment")] public IActionResult DownloadAttachment(int id) => Content("dl");
}
