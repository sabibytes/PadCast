namespace PadCast.Core;

/// <summary>
/// Follows UxPlay's recording messages ("Started recording to: …" / "Stopped recording").
/// UxPlay starts a new file for every connection and when the codec changes.
/// </summary>
public sealed class RecordingTracker
{
    private const string StartedText = "Started recording to:";

    /// <summary>The file being written right now, or null.</summary>
    public string? CurrentFile { get; private set; }
    public DateTime? StartedAt { get; private set; }

    /// <summary>Raised when a file is finished: (path, when it started).</summary>
    public event Action<string, DateTime>? Saved;
    public event Action? Changed;

    public void ProcessLine(string line, DateTime now)
    {
        var i = line.IndexOf(StartedText, StringComparison.Ordinal);
        if (i >= 0)
        {
            var path = line[(i + StartedText.Length)..].Trim();
            if (path.Length == 0) return;
            Finish();
            CurrentFile = path;
            StartedAt = now;
            Changed?.Invoke();
            return;
        }
        if (line.Contains("Stopped recording", StringComparison.Ordinal)) Finish();
    }

    /// <summary>The receiver stopped: whatever was being written is done.</summary>
    public void Finish()
    {
        if (CurrentFile is not { } file || StartedAt is not { } start) return;
        CurrentFile = null;
        StartedAt = null;
        Saved?.Invoke(file, start);
        Changed?.Invoke();
    }

    /// <summary>"1.2 GB", "48 MB", "900 KB".</summary>
    public static string FormatSize(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.0} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0} MB",
        _ => $"{Math.Max(0, bytes) / 1024:0} KB",
    };

    /// <summary>"0:42", "12:05", "1:02:09".</summary>
    public static string FormatDuration(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
}
