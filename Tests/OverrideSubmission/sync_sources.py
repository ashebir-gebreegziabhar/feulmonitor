"""Copies the real application sources into the two harness projects (run before building them).
Usage: python3 sync_sources.py   (from this folder)"""
import shutil, pathlib
here = pathlib.Path(__file__).parent; repo = here.parent.parent
src_vm = (repo / "ViewModels/FuelViewModels.cs").read_text(encoding="utf-8")
a = src_vm.index("public class OverrideRequestViewModel"); i = src_vm.index("{", a); d = 1; j = i + 1
while d:
    d += (src_vm[j] == "{") - (src_vm[j] == "}"); j += 1
hdr = """using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using GasStationSystem.Models;
namespace GasStationSystem.ViewModels;
public record StationOption(int Id, string Name);
"""
for h in ("harness_binding", "harness_render"):
    (here / h / "ViewModels.cs").write_text(hdr + src_vm[a:j] + "\n", encoding="utf-8")
    shutil.copy(repo / "Models/OverrideRequestAttachment.cs", here / h / "Attachment.cs")
shutil.copy(repo / "Views/Override/Request.cshtml", here / "harness_render/Views/Override/Request.cshtml")
print("harness sources synced from the real application files")
