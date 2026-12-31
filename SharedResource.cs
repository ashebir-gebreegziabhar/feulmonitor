namespace GasStationSystem;

// Marker class only — has no members. Its sole purpose is to give the resource files
// (Resources/SharedResource.resx, Resources/SharedResource.am.resx, ...) a type to
// anchor to, so the app can inject IStringLocalizer<SharedResource> anywhere
// (controllers, views, view models) and get one shared translation dictionary instead
// of a separate resx per class.
//
// IMPORTANT: this class deliberately lives in the GasStationSystem namespace (project
// root), NOT GasStationSystem.Resources, even though the .resx files physically live in
// the Resources/ folder. ASP.NET Core's resource lookup combines ResourcesPath +
// (the type's namespace with the app's root namespace stripped off) to find the
// embedded resource. If this class were namespaced GasStationSystem.Resources while
// ResourcesPath is also "Resources", the lookup path gets "Resources" appended twice
// (GasStationSystem.Resources.Resources.SharedResource) which never matches the actual
// compiled resource name (GasStationSystem.Resources.SharedResource) — the localizer
// then silently finds nothing, for every culture, including English. Keeping this class
// out of the Resources namespace avoids that collision entirely.
//
// To add a new language: create Resources/SharedResource.{culture}.resx (e.g.
// SharedResource.fr.resx for French) with the same keys as SharedResource.resx, then add
// that culture code to SupportedCultures in Program.cs and to the language switcher list
// in _Layout.cshtml. No other code changes are required — this is the whole point of
// centralizing on one shared resource file instead of scattering resx files per view.
public class SharedResource
{
}
