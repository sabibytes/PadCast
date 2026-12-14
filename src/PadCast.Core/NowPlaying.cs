namespace PadCast.Core;

/// <summary>Song info from UxPlay's -md file ("Title: …", "Artist: …" lines).</summary>
public sealed record NowPlaying(string? Title, string? Artist, string? Album)
{
    public bool IsEmpty => Title == null && Artist == null && Album == null;

    public static NowPlaying Parse(string? text)
    {
        string? title = null, artist = null, album = null, albumArtist = null;
        foreach (var raw in (text ?? "").Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var colon = line.IndexOf(": ", StringComparison.Ordinal);
            if (colon <= 0) continue;
            var value = line[(colon + 2)..].Trim();
            if (value.Length == 0) continue;
            switch (line[..colon])
            {
                case "Title": title = value; break;
                case "Artist": artist = value; break;
                case "Album": album = value; break;
                case "Album artist": albumArtist = value; break;
            }
        }
        return new NowPlaying(title, artist ?? albumArtist, album);
    }
}
