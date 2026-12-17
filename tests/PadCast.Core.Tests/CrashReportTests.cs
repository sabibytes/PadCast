using PadCast.Core;
using Xunit;

namespace PadCast.Core.Tests;

public class CrashReportTests
{
    [Fact]
    public void ShortReportFitsWhole()
    {
        var url = CrashReport.IssueUrl("PadCast crashed", CrashReport.Body("Error", "Boom"));
        Assert.StartsWith("https://github.com/sabibytes/PadCast/issues/new?labels=bug&title=PadCast%20crashed&body=", url);
        var body = Uri.UnescapeDataString(url[(url.IndexOf("&body=", StringComparison.Ordinal) + 6)..]);
        Assert.Contains("```\nBoom\n```", body);
        Assert.DoesNotContain("clipboard", body);
    }

    [Fact]
    public void LongReportIsCutByLinesWithANote()
    {
        var details = string.Join("\n", Enumerable.Range(0, 2000).Select(i => $"log line {i} with ümlauts & symbols"));
        var url = CrashReport.IssueUrl("PadCast crashed", CrashReport.Body("Log", details));
        Assert.True(url.Length <= CrashReport.MaxUrlLength, $"{url.Length}");
        var body = Uri.UnescapeDataString(url[(url.IndexOf("&body=", StringComparison.Ordinal) + 6)..]);
        Assert.Contains("log line 0 with ümlauts & symbols", body);
        Assert.Contains("full text is on your clipboard", body);
        // The cut code block is closed before the note.
        Assert.Equal(0, (body.Split("```").Length - 1) % 2);
        // Only whole lines.
        foreach (var line in body.Split('\n').Where(l => l.StartsWith("log line", StringComparison.Ordinal)))
            Assert.EndsWith("symbols", line);
    }

    [Fact]
    public void DescribeIncludesInnerExceptions()
    {
        Exception ex;
        try { throw new InvalidOperationException("outer", new IOException("inner")); }
        catch (Exception e) { ex = e; }
        var text = CrashReport.Describe(ex);
        Assert.StartsWith("System.InvalidOperationException: outer", text);
        Assert.Contains("Caused by: System.IO.IOException: inner", text);
        Assert.Contains("DescribeIncludesInnerExceptions", text);
    }
}
