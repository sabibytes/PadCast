using System.Text.RegularExpressions;

namespace PadCast.Core;

/// <summary>
/// The name iPads show in Screen Mirroring. Every PC needs its own: UxPlay's network announcer can't
/// sort out two receivers with the same name, and iPads then flip between them.
/// The default comes from the PC, never from the person: everyone on the network sees it.
/// </summary>
public static partial class ReceiverName
{
    public const string OldDefault = "PadCast";

    /// <summary>
    /// "PadCast on Gaming-PC" when the PC has a name someone chose, "PadCast 3K2Q" for Windows'
    /// random ones (DESKTOP-7F3K2Q), "PadCast" when there's nothing to go on.
    /// </summary>
    public static string Suggest(string? hostName)
    {
        var host = new string((hostName ?? "").Trim().Where(c => char.IsLetterOrDigit(c) || c == '-').ToArray()).Trim('-');
        if (host.Length == 0) return OldDefault;
        if (RandomWindowsName().IsMatch(host) || host.Length > 20)
        {
            var tag = new string(host.Where(char.IsLetterOrDigit).ToArray());
            return $"{OldDefault} {tag[^Math.Min(4, tag.Length)..].ToUpperInvariant()}";
        }
        return $"{OldDefault} on {host}";
    }

    /// <summary>
    /// The name versions 0.5.1 to 1.0 picked from the Windows account ("Sebastian's PadCast"), so it can be
    /// swapped for a neutral one. Names the user typed themselves never match and are kept.
    /// </summary>
    public static bool IsOldPersonalName(string name, string? displayName, string? userName)
    {
        foreach (var source in new[] { displayName, userName })
        {
            var person = FirstName(source);
            if (person == null) continue;
            var old = person + (person.EndsWith('s') || person.EndsWith('x') || person.EndsWith('z') ? "' PadCast" : "'s PadCast");
            if (string.Equals(name.Trim(), old, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    private static readonly HashSet<string> Generic = new(StringComparer.OrdinalIgnoreCase)
    {
        "user", "admin", "administrator", "owner", "pc", "guest", "default", "windows", "benutzer", "besitzer",
    };

    /// <summary>The first-name rule the old default used.</summary>
    private static string? FirstName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var part = name.Split('\\').Last().Split(' ', '.', '_', '@', '-').FirstOrDefault(p => p.Length > 0);
        if (part == null || part.Length < 2 || part.Length > 20 || !part.All(char.IsLetter) || Generic.Contains(part))
            return null;
        return char.ToUpperInvariant(part[0]) + part[1..];
    }

    /// <summary>Names Windows makes up at setup: DESKTOP-7F3K2Q, LAPTOP-AB12CD3E, WIN-…, MININT-…</summary>
    [GeneratedRegex(@"^(DESKTOP|LAPTOP|WIN|PC|MININT|YOGA|SURFACE)-[A-Z0-9]{4,}$", RegexOptions.IgnoreCase)]
    private static partial Regex RandomWindowsName();
}
