namespace SurveyBuilder.Client;

/// <summary>Presentation shared by MVC and respondent components.</summary>
public sealed class SurveyUiOptions
{
    /// <summary>Render single-choice answers as a dropdown without changing the schema.</summary>
    public bool RenderRadioAsSelect { get; set; }
    /// <summary>Host and Custom omit bundled styles unless explicitly enabled.</summary>
    public SurveyThemeMode ThemeMode { get; set; }
    /// <summary>Application-relative Razor layout path.</summary>
    public string? Layout { get; set; }
    /// <summary>Alias for Layout when configuring host layouts by path.</summary>
    public string? LayoutPath { get => Layout; set => Layout = value; }
    /// <summary>Allow the separate, developer-only C# editor. Declarative rules are always available.</summary>
    public bool EnableDeveloperEditor { get; set; }
    /// <summary>Override the selected theme's stylesheet preference.</summary>
    public bool? UseDefaultStyles { get; set; }
    /// <summary>Disable when the host already starts Blazor Server.</summary>
    public bool IncludeServerScript { get; set; } = true;
    /// <summary>Resolved style preference.</summary>
    public bool DefaultStylesEnabled => UseDefaultStyles ?? ThemeMode == SurveyThemeMode.Default;
    /// <summary>CSS class lists, supplied by the application.</summary>
    public SurveyUiClasses Classes { get; set; } = new();
}

/// <summary>Presentation presets.</summary>
public enum SurveyThemeMode
{
    /// <summary>Standalone with bundled styles.</summary>
    Default,
    /// <summary>Use the host shared layout.</summary>
    Host,
    /// <summary>Explicit layout or unstyled standalone.</summary>
    Custom
}

/// <summary>Optional classes for semantic elements.</summary>
public sealed class SurveyUiClasses
{
    /// <summary>Card CSS classes.</summary>
    public string Card { get; set; } = string.Empty;
    /// <summary>CardHeader CSS classes.</summary>
    public string CardHeader { get; set; } = string.Empty;
    /// <summary>CardBody CSS classes.</summary>
    public string CardBody { get; set; } = string.Empty;
    /// <summary>Title CSS classes.</summary>
    public string Title { get; set; } = string.Empty;
    /// <summary>Input CSS classes.</summary>
    public string Input { get; set; } = string.Empty;
    /// <summary>Select CSS classes.</summary>
    public string Select { get; set; } = string.Empty;
    /// <summary>Label CSS classes.</summary>
    public string Label { get; set; } = string.Empty;
    /// <summary>Check CSS classes.</summary>
    public string Check { get; set; } = string.Empty;
    /// <summary>PrimaryButton CSS classes.</summary>
    public string PrimaryButton { get; set; } = string.Empty;
    /// <summary>SecondaryButton CSS classes.</summary>
    public string SecondaryButton { get; set; } = string.Empty;
    /// <summary>DangerButton CSS classes.</summary>
    public string DangerButton { get; set; } = string.Empty;
    /// <summary>ValidationError CSS classes.</summary>
    public string ValidationError { get; set; } = string.Empty;
    /// <summary>Table CSS classes.</summary>
    public string Table { get; set; } = string.Empty;
}
