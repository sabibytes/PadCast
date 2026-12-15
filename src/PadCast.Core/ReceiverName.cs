namespace PadCast.Core;

/// <summary>
/// The name iPads show in Screen Mirroring. Every PC needs its own: UxPlay's network announcer can't
/// sort out two receivers with the same name, and iPads then flip between them.
/// </summary>
public static class ReceiverName
{
    public const string OldDefault = "PadCast";

    private static readonly HashSet<string> Generic = new(StringComparer.OrdinalIgnoreCase)
    {
        "user", "admin", "administrator", "owner", "pc", "guest", "default", "windows", "benutzer", "besitzer",
    };

    /// <summary>"Sebastian's PadCast" from the Windows account, else "PadCast" plus a bit of the PC name.</summary>
    public static string Suggest(string? displayName, string? userName, string machineName)
    {
        var person = FirstName(displayName) ?? FirstName(userName);
        if (person != null)
            return person + (person.EndsWith('s') || person.EndsWith('x') || person.EndsWith('z') ? "' PadCast" : "'s PadCast");
        var tag = new string(machineName.Where(char.IsLetterOrDigit).ToArray());
        return tag.Length == 0 ? OldDefault : $"{OldDefault} {tag[^Math.Min(4, tag.Length)..].ToUpperInvariant()}";
    }

    private static string? FirstName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        // "Sebastian Müller" -> "Sebastian"; "sebastian.mueller" -> "Sebastian"; "DOMAIN\\seb" -> "Seb".
        var part = name.Split('\\').Last().Split(' ', '.', '_', '@', '-').FirstOrDefault(p => p.Length > 0);
        if (part == null || part.Length < 2 || part.Length > 20 || !part.All(char.IsLetter) || Generic.Contains(part))
            return null;
        return char.ToUpperInvariant(part[0]) + part[1..];
    }
}
