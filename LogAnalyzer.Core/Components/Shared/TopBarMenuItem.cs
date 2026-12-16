namespace LogAnalyzer.Components.Shared;

/// <summary>
/// One choice in a <see cref="TopBarMenu"/>: the value it reports and the label shown in the list. An item with an
/// <see cref="Href"/> is a link instead: <see cref="External"/> opens it in a new window, as the WebView sends such
/// links to the system browser. <see cref="Icon"/> is a Material icon name; <see cref="SvgPath"/> is SVG path data for a
/// brand mark, which Material Icons does not have. SvgPath wins when both are given.
/// </summary>
public sealed record TopBarMenuItem(
    string Value,
    string Label,
    string? Href = null,
    bool External = false,
    string? Icon = null,
    string? SvgPath = null);
