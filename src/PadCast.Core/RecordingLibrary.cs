using System.Buffers.Binary;
using System.Globalization;
using System.Text.RegularExpressions;

namespace PadCast.Core;

/// <summary>One video in the recordings folder.</summary>
public sealed record RecordingFile(string Path, DateTime Started, long Size, TimeSpan? Length)
{
    public string Title => System.IO.Path.GetFileNameWithoutExtension(Path);
}

/// <summary>
/// File names and the list of recordings. UxPlay writes "PadCast_2026-12-15_18-20-04.1.H265.AAC.mp4";
/// once a file is done PadCast renames it to "2026-12-15 18-20 iPad Air.mp4".
/// </summary>
public static partial class RecordingLibrary
{
    public static readonly string[] Extensions = [".mp4", ".mov", ".m4v"];

    /// <summary>"2026-12-15 18-20 iPad Air.mp4". The device part is left out when unknown.</summary>
    public static string FriendlyName(DateTime started, string? device, string extension = ".mp4")
    {
        var name = started.ToString("yyyy-MM-dd HH-mm", CultureInfo.InvariantCulture);
        var clean = CleanPart(device);
        if (clean.Length > 0) name += " " + clean;
        return name + extension;
    }

    /// <summary>Makes text safe for a file name: no path characters, no trailing dots, at most 60 characters.</summary>
    public static string CleanPart(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var bad = System.IO.Path.GetInvalidFileNameChars().Concat(['<', '>', ':', '"', '/', '\\', '|', '?', '*']).ToHashSet();
        var chars = text.Select(c => bad.Contains(c) || char.IsControl(c) ? ' ' : c).ToArray();
        var clean = Spaces().Replace(new string(chars), " ").Trim().TrimEnd('.', ' ');
        if (clean.Length > 60) clean = clean[..60].TrimEnd('.', ' ');
        return clean;
    }

    /// <summary>A path in <paramref name="folder"/> for <paramref name="fileName"/> that isn't taken: "name (2).mp4" and so on.</summary>
    public static string FreePath(string folder, string fileName, Func<string, bool> exists)
    {
        var path = System.IO.Path.Combine(folder, fileName);
        if (!exists(path)) return path;
        var stem = System.IO.Path.GetFileNameWithoutExtension(fileName);
        var ext = System.IO.Path.GetExtension(fileName);
        for (var n = 2; ; n++)
        {
            path = System.IO.Path.Combine(folder, $"{stem} ({n}){ext}");
            if (!exists(path)) return path;
        }
    }

    /// <summary>Whether the name is UxPlay's own ("PadCast_…" with codec parts), so PadCast may rename it.</summary>
    public static bool IsRawName(string fileName) => RawName().IsMatch(System.IO.Path.GetFileName(fileName));

    /// <summary>When the recording started, read from either kind of name; null for names the user chose.</summary>
    public static DateTime? StartedFromName(string fileName)
    {
        var name = System.IO.Path.GetFileName(fileName);
        var m = RawName().Match(name);
        if (m.Success &&
            DateTime.TryParseExact(m.Groups["t"].Value, "yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture,
                                   DateTimeStyles.None, out var raw))
            return raw;
        m = FriendlyPattern().Match(name);
        if (m.Success &&
            DateTime.TryParseExact(m.Groups["t"].Value, "yyyy-MM-dd HH-mm", CultureInfo.InvariantCulture,
                                   DateTimeStyles.None, out var friendly))
            return friendly;
        return null;
    }

    /// <summary>
    /// The length stored in an MP4/MOV file (moov → mvhd). Null when the file is still being written,
    /// is cut off or isn't an MP4.
    /// </summary>
    public static TimeSpan? ReadLength(Stream s)
    {
        try
        {
            var moov = FindBox(s, 0, s.Length, "moov");
            if (moov is not { } m) return null;
            var mvhd = FindBox(s, m.Start, m.End, "mvhd");
            if (mvhd is not { } h) return null;
            s.Position = h.Start;
            Span<byte> b = stackalloc byte[32];
            if (s.Read(b) < 32) return null;
            uint timescale;
            ulong duration;
            if (b[0] == 1) { timescale = BinaryPrimitives.ReadUInt32BigEndian(b[20..]); duration = BinaryPrimitives.ReadUInt64BigEndian(b[24..]); }
            else { timescale = BinaryPrimitives.ReadUInt32BigEndian(b[12..]); duration = BinaryPrimitives.ReadUInt32BigEndian(b[16..]); }
            var seconds = timescale == 0 || duration == 0 || duration == uint.MaxValue
                ? FragmentedSeconds(s, m) // not finished cleanly: the length isn't in the header
                : duration / (double)timescale;
            return seconds is > 0 and < 7 * 24 * 3600 ? TimeSpan.FromSeconds(seconds) : null;
        }
        catch (IOException) { return null; }
    }

    /// <summary>
    /// UxPlay writes a recording in pieces of two seconds and only puts the total length in the header when
    /// the iPad disconnects. After "Stop receiver" it isn't there, so work it out from the last pieces:
    /// each says when it starts and how long its samples are.
    /// </summary>
    private static double FragmentedSeconds(Stream s, (long Start, long End) moov)
    {
        var timescales = new Dictionary<uint, uint>();
        foreach (var trak in Boxes(s, moov.Start, moov.End).Where(b => b.Type == "trak"))
        {
            if (FindBox(s, trak.Start, trak.End, "tkhd") is not { } tkhd ||
                FindBox(s, trak.Start, trak.End, "mdia") is not { } mdia ||
                FindBox(s, mdia.Start, mdia.End, "mdhd") is not { } mdhd) continue;
            var id = ReadUInt32(s, tkhd.Start + (ReadUInt32(s, tkhd.Start) >> 24 == 1 ? 20 : 12));
            timescales[id] = ReadUInt32(s, mdhd.Start + (ReadUInt32(s, mdhd.Start) >> 24 == 1 ? 20 : 12));
        }

        var end = 0.0;
        // Sound and picture come in separate pieces, so the very last one isn't always the latest.
        foreach (var moof in Boxes(s, 0, s.Length).Where(b => b.Type == "moof").TakeLast(4).ToList())
        foreach (var traf in Boxes(s, moof.Start, moof.End).Where(b => b.Type == "traf").ToList())
        {
            if (FindBox(s, traf.Start, traf.End, "tfhd") is not { } tfhd ||
                FindBox(s, traf.Start, traf.End, "tfdt") is not { } tfdt) continue;
            if (!timescales.TryGetValue(ReadUInt32(s, tfhd.Start + 4), out var timescale) || timescale == 0) continue;

            var flags = ReadUInt32(s, tfhd.Start);
            var at = tfhd.Start + 8 + ((flags & 0x1) != 0 ? 8 : 0) + ((flags & 0x2) != 0 ? 4 : 0);
            var usual = (flags & 0x8) != 0 ? ReadUInt32(s, at) : 0;

            double time = ReadUInt32(s, tfdt.Start) >> 24 == 1
                ? ReadUInt32(s, tfdt.Start + 4) * 4294967296.0 + ReadUInt32(s, tfdt.Start + 8)
                : ReadUInt32(s, tfdt.Start + 4);
            foreach (var trun in Boxes(s, traf.Start, traf.End).Where(b => b.Type == "trun").ToList())
            {
                var has = ReadUInt32(s, trun.Start);
                var count = ReadUInt32(s, trun.Start + 4);
                if ((has & 0x100) == 0) { time += (double)usual * count; continue; }
                var sample = trun.Start + 8 + ((has & 0x1) != 0 ? 4 : 0) + ((has & 0x4) != 0 ? 4 : 0);
                var size = 4 * System.Numerics.BitOperations.PopCount(has & 0xF00);
                for (uint i = 0; i < count && sample + size <= trun.End; i++, sample += size) time += ReadUInt32(s, sample);
            }
            end = Math.Max(end, time / timescale);
        }
        return end;
    }

    private static uint ReadUInt32(Stream s, long at)
    {
        Span<byte> b = stackalloc byte[4];
        s.Position = at;
        s.ReadExactly(b); // EndOfStreamException is an IOException: "length unknown"
        return BinaryPrimitives.ReadUInt32BigEndian(b);
    }

    /// <summary>The complete boxes between start and end. Stops at one that's cut off.</summary>
    private static IEnumerable<(string Type, long Start, long End)> Boxes(Stream s, long start, long end)
    {
        var head = new byte[16];
        for (var pos = start; pos + 8 <= end;)
        {
            s.Position = pos;
            if (s.ReadAtLeast(head.AsSpan(0, 8), 8, throwOnEndOfStream: false) < 8) yield break;
            long size = BinaryPrimitives.ReadUInt32BigEndian(head);
            var header = 8;
            if (size == 1)
            {
                if (s.ReadAtLeast(head.AsSpan(8, 8), 8, throwOnEndOfStream: false) < 8) yield break;
                size = (long)BinaryPrimitives.ReadUInt64BigEndian(head.AsSpan(8));
                header = 16;
            }
            else if (size == 0) size = end - pos;
            if (size < header || size > end - pos) yield break;
            yield return (System.Text.Encoding.ASCII.GetString(head, 4, 4), pos + header, pos + size);
            pos += size;
        }
    }

    /// <summary>Finds a box by type between start and end; returns where its contents start and end.</summary>
    private static (long Start, long End)? FindBox(Stream s, long start, long end, string type)
    {
        Span<byte> head = stackalloc byte[16];
        var pos = start;
        while (pos + 8 <= end)
        {
            s.Position = pos;
            if (s.Read(head[..8]) < 8) return null;
            long size = BinaryPrimitives.ReadUInt32BigEndian(head);
            var header = 8;
            if (size == 1)
            {
                if (s.Read(head[8..16]) < 8) return null;
                size = (long)BinaryPrimitives.ReadUInt64BigEndian(head[8..]);
                header = 16;
            }
            else if (size == 0) size = end - pos;
            if (size < header || pos + size > end) return null;
            if (head[4] == type[0] && head[5] == type[1] && head[6] == type[2] && head[7] == type[3])
                return (pos + header, pos + size);
            pos += size;
        }
        return null;
    }

    /// <summary>All recordings in the folder, newest first.</summary>
    public static List<RecordingFile> List(string folder)
    {
        var list = new List<RecordingFile>();
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return list;
        foreach (var path in Directory.EnumerateFiles(folder))
        {
            if (!Extensions.Contains(System.IO.Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)) continue;
            try
            {
                var info = new FileInfo(path);
                TimeSpan? length = null;
                try
                {
                    using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    length = ReadLength(fs);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                var started = StartedFromName(path) ?? info.CreationTime;
                list.Add(new RecordingFile(path, started, info.Length, length));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return list.OrderByDescending(r => r.Started).ThenBy(r => r.Path, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>"Today 18:20", "Yesterday 09:05", "Mon 14 Dec 18:20", "14 Dec 2025 18:20".</summary>
    public static string When(DateTime started, DateTime now)
    {
        var c = CultureInfo.CurrentCulture;
        var time = started.ToString("t", c);
        var days = (now.Date - started.Date).Days;
        return days switch
        {
            0 => "Today " + time,
            1 => "Yesterday " + time,
            > 1 and < 7 => started.ToString("dddd", c) + " " + time,
            _ when started.Year == now.Year => started.ToString("d MMM", c) + " " + time,
            _ => started.ToString("d MMM yyyy", c) + " " + time,
        };
    }

    [GeneratedRegex(@"^PadCast_(?<t>\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2})(\.\d+)?(\.[A-Za-z0-9]+)*\.(mp4|mov|m4v)$", RegexOptions.IgnoreCase)]
    private static partial Regex RawName();

    [GeneratedRegex(@"^(?<t>\d{4}-\d{2}-\d{2} \d{2}-\d{2})( |\.| \()", RegexOptions.IgnoreCase)]
    private static partial Regex FriendlyPattern();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
