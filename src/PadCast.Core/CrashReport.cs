using System.Text;

namespace PadCast.Core;

/// <summary>
/// Turns a crash into a GitHub issue link with the details filled in. Nothing is sent by PadCast:
/// the link opens in the browser, and the user reads the text before submitting it.
/// </summary>
public static class CrashReport
{
    /// <summary>GitHub ignores (or refuses) much longer "new issue" links; stay well below ~8000 characters.</summary>
    public const int MaxUrlLength = 7000;

    private const string NewIssue = "https://github.com/" + AppUpdate.Repo + "/issues/new";

    /// <summary>
    /// A "new issue" link with title and body. A body too long for a link is cut, with a note to paste
    /// the full text (which the caller puts on the clipboard).
    /// </summary>
    public static string IssueUrl(string title, string body)
    {
        var head = $"{NewIssue}?labels=bug&title={Uri.EscapeDataString(title)}&body=";
        var encoded = Uri.EscapeDataString(body);
        if (head.Length + encoded.Length <= MaxUrlLength) return head + encoded;

        const string note = "\n\n(Cut here, the full text is on your clipboard: paste it below this line.)\n";
        const string fence = "\n```";
        var room = MaxUrlLength - head.Length - Uri.EscapeDataString(fence + note).Length;
        // Cut by whole lines so no escape sequence or line is broken in half.
        var kept = new StringBuilder();
        var used = 0;
        foreach (var line in body.Split('\n'))
        {
            var piece = Uri.EscapeDataString(line + "\n").Length;
            if (used + piece > room) break;
            kept.Append(line).Append('\n');
            used += piece;
        }
        var text = kept.ToString().TrimEnd('\n');
        // Close a code block the cut left open, so the note isn't shown as code.
        if (CountFences(text) % 2 == 1) text += fence;
        return head + Uri.EscapeDataString(text + note);
    }

    private static int CountFences(string text)
    {
        var count = 0;
        for (var i = text.IndexOf("```", StringComparison.Ordinal); i >= 0; i = text.IndexOf("```", i + 3, StringComparison.Ordinal))
            count++;
        return count;
    }

    /// <summary>The exception as text for a report: type, message and stack, inner exceptions included.</summary>
    public static string Describe(Exception ex)
    {
        var b = new StringBuilder();
        var depth = 0;
        for (var e = ex; e != null && depth < 5; e = e.InnerException, depth++)
        {
            if (depth > 0) b.AppendLine().Append("Caused by: ");
            b.Append(e.GetType().FullName).Append(": ").AppendLine(e.Message);
            if (e.StackTrace is { } stack)
                foreach (var line in stack.Split('\n').Take(25)) b.AppendLine(line.TrimEnd('\r'));
        }
        return b.ToString().TrimEnd();
    }

    /// <summary>The issue text: what the user was doing (for them to fill in), then the details.</summary>
    public static string Body(string what, string details) =>
        "**What were you doing when it happened?**\n\n\n\n" +
        $"**{what}**\n\n```\n{details.Trim()}\n```\n";
}
