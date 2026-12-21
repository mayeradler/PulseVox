using System;
using System.Diagnostics;
using System.Reflection;

namespace PulseVox.Core;

public static class FeedbackLinks
{
    public const string RepoIssuesNewUrl = "https://github.com/mayeradler/PulseVox/issues/new";
    private const string BugReportTemplate = "bug_report.yml";
    private const string FeedbackTemplate = "feedback.yml";

    public static string GetAppVersion()
    {
        var infoVersion = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

        if (!string.IsNullOrWhiteSpace(infoVersion))
        {
            int plusIndex = infoVersion.IndexOf('+');
            return plusIndex > 0 ? infoVersion[..plusIndex] : infoVersion;
        }

        return Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.1";
    }

    public static string BuildBugReportUrl(string? version = null, string? osVersion = null, string? modelId = null)
    {
        string appVersion = string.IsNullOrWhiteSpace(version) ? GetAppVersion() : version.Trim();
        string os = string.IsNullOrWhiteSpace(osVersion) ? Environment.OSVersion.VersionString : osVersion.Trim();
        string model = string.IsNullOrWhiteSpace(modelId) ? string.Empty : modelId.Trim();

        string url = $"{RepoIssuesNewUrl}?template={BugReportTemplate}" +
                     $"&platform=Windows" +
                     $"&version={Uri.EscapeDataString(appVersion)}" +
                     $"&os={Uri.EscapeDataString(os)}";

        if (!string.IsNullOrEmpty(model))
        {
            url += $"&model={Uri.EscapeDataString(model)}";
        }

        return url;
    }

    public static string BuildFeedbackUrl(string? version = null)
    {
        string appVersion = string.IsNullOrWhiteSpace(version) ? GetAppVersion() : version.Trim();

        return $"{RepoIssuesNewUrl}?template={FeedbackTemplate}" +
               $"&platform=Windows" +
               $"&version={Uri.EscapeDataString(appVersion)}";
    }

    public static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore shell launch errors.
        }
    }
}
