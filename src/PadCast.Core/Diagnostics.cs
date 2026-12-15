using System.Text.RegularExpressions;

namespace PadCast.Core;

/// <summary>
/// Builds the "Copy diagnostics" text and takes personal things out of it: the PIN, device IDs,
/// addresses, names of people's devices, the Windows user and PC name.
/// </summary>
public static partial class Diagnostics
{
    public const string Hidden = "[hidden]";

    /// <summary>The settings as JSON with everything personal replaced.</summary>
    public static string SettingsJson(ReceiverSettings settings)
    {
        var s = settings.Clone();
        s.Pin = s.Pin.Length > 0 ? Hidden : "";
        if (s.DeviceName != new ReceiverSettings().DeviceName) s.DeviceName = Hidden;
        // Keep what helps (how many, which models), drop who and which.
        s.AllowedDevices = s.AllowedDevices.Select(Anonymous).ToList();
        s.BlockedDevices = s.BlockedDevices.Select(Anonymous).ToList();
        return s.ToJson();
    }

    private static KnownDevice Anonymous(KnownDevice d) => new() { Id = Hidden, Name = Hidden, Model = d.Model };

    /// <summary>Words to take out of any text, longest first so a name containing another goes whole.</summary>
    public static IReadOnlyList<string> SecretsFrom(ReceiverSettings settings, params string?[] more) =>
        settings.AllowedDevices.Concat(settings.BlockedDevices).Select(d => d.Name)
            .Append(settings.Pin)
            .Append(settings.DeviceName == new ReceiverSettings().DeviceName ? null : settings.DeviceName)
            .Concat(more)
            .Where(w => !string.IsNullOrWhiteSpace(w) && w!.Trim().Length >= 3 || IsPin(w))
            .Select(w => w!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(w => w.Length)
            .ToList();

    private static bool IsPin(string? w) => w is { Length: > 0 } && w.All(char.IsDigit);

    public static string Redact(string text, IEnumerable<string> secrets)
    {
        foreach (var secret in secrets)
        {
            // Whole words only, so a user called "max" doesn't break "maximum". A PIN must also not sit
            // inside a time or a size.
            var edge = IsPin(secret) ? @"[\w.:]" : @"\w";
            text = Regex.Replace(text, $@"(?<!{edge}){Regex.Escape(secret)}(?!{edge})", Hidden, RegexOptions.IgnoreCase);
        }
        text = Mac().Replace(text, "xx:xx:xx:xx:xx:xx");
        text = Ipv4().Replace(text, m => m.Value is "0.0.0.0" or "127.0.0.1" ? m.Value : "x.x.x.x");
        text = Ipv6().Replace(text, m => m.Value.Contains("::") || m.Value.Count(c => c == ':') >= 5 ? "x::x" : m.Value);
        text = UserFolder().Replace(text, @"$1\[user]");
        // UxPlay names the device that connects; that is often a person's name.
        text = RequestFrom().Replace(text, $"$1{Hidden} (");
        return text;
    }

    [GeneratedRegex(@"\b[0-9A-Fa-f]{2}(?:[:-][0-9A-Fa-f]{2}){5}\b")]
    private static partial Regex Mac();

    [GeneratedRegex(@"(?<![\d.])(?:\d{1,3}\.){3}\d{1,3}(?![\d.])")]
    private static partial Regex Ipv4();

    [GeneratedRegex(@"(?<![\w:])[0-9A-Fa-f]{0,4}(?::[0-9A-Fa-f]{0,4}){2,7}(?![\w:])")]
    private static partial Regex Ipv6();

    [GeneratedRegex(@"(?i)([a-z]:\\Users)\\[^\\/\r\n""]+")]
    private static partial Regex UserFolder();

    [GeneratedRegex(@"(connection request from ).*? \(")]
    private static partial Regex RequestFrom();
}
