namespace Matinee.App.Diagnostics;

/// <summary>Matinee's issue forms on GitHub. The field names are the ids in <c>.github/ISSUE_TEMPLATE</c>.</summary>
public static class HelpLinks
{
    private const string NewIssue = "https://github.com/matinee-app/matinee/issues/new?template=";

    public static Uri SuggestFeature { get; } = new(NewIssue + "feature_request.yml");

    /// <summary>The bug form with these versions filled in; the user can change them there. Nothing but versions may ever
    /// go into the address: GitHub gets it as soon as the page opens.</summary>
    public static Uri ReportProblem(string? matinee, string? windows, string? jellyfin) =>
        new(NewIssue + "bug_report.yml" + Field("matinee-version", matinee) + Field("windows-version", windows) + Field("jellyfin-version", jellyfin));

    private static string Field(string id, string? value) =>
        string.IsNullOrWhiteSpace(value) ? "" : $"&{id}={Uri.EscapeDataString(value)}";
}
