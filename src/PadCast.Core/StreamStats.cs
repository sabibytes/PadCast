using System.Globalization;
using System.Xml.Linq;

namespace PadCast.Core;

/// <summary>
/// Collects the once-per-second performance report the iPad sends when UxPlay runs with -FPSdata.
/// UxPlay prints it as a plist XML spread over many log lines; this gathers the lines into one
/// report and keeps its numeric values. Field names are Apple's and not documented, so anything
/// is kept and <see cref="Fps"/> picks the most likely frame-rate field.
/// </summary>
public sealed class StreamStats
{
    private readonly List<string> _buffer = new();
    private bool _collecting;

    public IReadOnlyDictionary<string, double> Values { get; private set; } = new Dictionary<string, double>();
    public DateTime? UpdatedAt { get; private set; }
    public event Action? Updated;

    /// <summary>Feeds one log line. Returns true if the line belongs to a report (hide it from the log).</summary>
    public bool ProcessLine(string line)
    {
        var t = line.Trim();
        if (!_collecting)
        {
            if (!t.StartsWith("<?xml", StringComparison.Ordinal) && !t.StartsWith("<plist", StringComparison.Ordinal) &&
                !t.StartsWith("<!DOCTYPE plist", StringComparison.Ordinal))
                return false;
            _collecting = true;
            _buffer.Clear();
        }
        if (!t.StartsWith("<!DOCTYPE", StringComparison.Ordinal)) _buffer.Add(t);
        if (t.Contains("</plist>", StringComparison.Ordinal) || _buffer.Count > 500)
        {
            _collecting = false;
            Parse(string.Join("\n", _buffer));
            _buffer.Clear();
        }
        return true;
    }

    public void Reset()
    {
        _collecting = false;
        _buffer.Clear();
        Values = new Dictionary<string, double>();
        UpdatedAt = null;
        Updated?.Invoke();
    }

    private void Parse(string xml)
    {
        try
        {
            var start = xml.IndexOf("<plist", StringComparison.Ordinal);
            if (start < 0) return;
            var doc = XDocument.Parse(xml[start..]);
            var values = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var dict in doc.Descendants("dict"))
            {
                var children = dict.Elements().ToList();
                for (var i = 0; i + 1 < children.Count; i++)
                {
                    if (children[i].Name != "key") continue;
                    var v = children[i + 1];
                    if ((v.Name == "integer" || v.Name == "real") &&
                        double.TryParse(v.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                        values[children[i].Value] = d;
                }
            }
            if (values.Count == 0) return;
            Values = values;
            UpdatedAt = DateTime.Now;
            Updated?.Invoke();
        }
        catch (System.Xml.XmlException)
        {
            // A garbled report: skip it, the next one comes a second later.
        }
    }

    /// <summary>Frames per second the iPad reports sending, if the report has such a field.</summary>
    public double? Fps
    {
        get
        {
            foreach (var preferred in new[] { "FPS", "fps", "framesPerSecond", "frameRate" })
                if (Values.TryGetValue(preferred, out var v)) return v;
            foreach (var (key, v) in Values)
                if (key.Contains("fps", StringComparison.OrdinalIgnoreCase) &&
                    !key.Contains("dropped", StringComparison.OrdinalIgnoreCase) &&
                    !key.Contains("nominal", StringComparison.OrdinalIgnoreCase))
                    return v;
            return null;
        }
    }

    /// <summary>Short one-line summary of the remaining numeric values, for a tooltip.</summary>
    public string Describe() => string.Join("\n", Values.OrderBy(kv => kv.Key)
        .Select(kv => $"{kv.Key}: {kv.Value.ToString("0.##", CultureInfo.InvariantCulture)}"));
}
