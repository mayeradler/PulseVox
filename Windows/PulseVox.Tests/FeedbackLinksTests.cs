using PulseVox.Core;
using Xunit;

namespace PulseVox.Tests;

public class FeedbackLinksTests
{
    [Fact]
    public void BuildBugReportUrl_IncludesTemplateAndEncodedMetadata()
    {
        string url = FeedbackLinks.BuildBugReportUrl(
            version: "1.0.1",
            osVersion: "Microsoft Windows NT 10.0.22631.0",
            modelId: "gemini-flash-latest");

        Assert.StartsWith("https://github.com/mayeradler/PulseVox/issues/new?", url);
        Assert.Contains("template=bug_report.yml", url);
        Assert.Contains("platform=Windows", url);
        Assert.Contains("version=1.0.1", url);
        Assert.Contains("os=Microsoft%20Windows%20NT%2010.0.22631.0", url);
        Assert.Contains("model=gemini-flash-latest", url);
    }

    [Fact]
    public void BuildBugReportUrl_OmitsModelWhenBlank()
    {
        string url = FeedbackLinks.BuildBugReportUrl(version: "1.0.1", osVersion: "Win11", modelId: "  ");

        Assert.DoesNotContain("&model=", url);
    }

    [Fact]
    public void BuildFeedbackUrl_IncludesTemplatePlatformAndVersion()
    {
        string url = FeedbackLinks.BuildFeedbackUrl(version: "1.0.1");

        Assert.StartsWith("https://github.com/mayeradler/PulseVox/issues/new?", url);
        Assert.Contains("template=feedback.yml", url);
        Assert.Contains("platform=Windows", url);
        Assert.Contains("version=1.0.1", url);
    }
}
