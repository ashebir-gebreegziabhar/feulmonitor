namespace GasStationSystem.Navigation;

// A single sidebar entry. Parent items (with Children) render as a collapsible group;
// leaf items (with Controller/Action set) render as a link. Nesting is unlimited — a
// child can itself have children, rendered by the same recursive template.
public class NavItem
{
    public string LabelKey { get; set; } = string.Empty; // SharedResource key
    public string Icon { get; set; } = "bi-dot";
    public string? Controller { get; set; }
    public string? Action { get; set; }

    // Null = visible to any authenticated user. Otherwise the user must be in at least
    // one of these roles. Parent items with no Controller/Action of their own don't need
    // Roles set explicitly — MenuBuilder.FilterVisible hides a parent automatically once
    // none of its children are visible, so role logic only has to live on the leaves.
    public string[]? Roles { get; set; }

    // Colour tone for top-level entries in the sidebar: "orange", "blue" (default) or "slate".
    public string Tone { get; set; } = "blue";

    public List<NavItem> Children { get; set; } = new();

    public bool IsLeaf => Children.Count == 0;
}
