namespace SurveyBuilder.Client;

/// <summary>Local route prefixes, relative to the application's PathBase.</summary>
public sealed class SurveyRoutes
{
    /// <summary>Designer and validation editor.</summary>
    public string Builder { get; set; } = "survey-builder";
    /// <summary>Cross-application administration.</summary>
    public string Platform { get; set; } = "survey-platform";
    /// <summary>Same-origin respondent and antiforgery endpoints.</summary>
    public string Response { get; set; } = "survey-response";

    /// <summary>Reject absolute URLs, route parameters, traversal and overlapping prefixes.</summary>
    public bool Valid()
    {
        string[] paths = [Builder, Platform, Response];
        if (paths.Any(path => string.IsNullOrEmpty(path) || path.Length > 200 ||
            path.Split('/').Any(part => part.Length == 0 ||
                part.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_'))))
            return false;
        return paths.All(path => paths.Count(other =>
            (other + "/").StartsWith(path + "/", StringComparison.OrdinalIgnoreCase)) == 1);
    }
}

/// <summary>Marks optional management controllers for the host's builder route and authorization conventions.</summary>
public interface ISurveyManagementController;
