using PadCast.Core;
using Xunit;

public class HotkeyTests
{
    [Theory]
    [InlineData("F5", HotkeyModifiers.None, "F5")]
    [InlineData("Ctrl+Shift+S", HotkeyModifiers.Ctrl | HotkeyModifiers.Shift, "S")]
    [InlineData("shift+ctrl+D1", HotkeyModifiers.Ctrl | HotkeyModifiers.Shift, "D1")]
    [InlineData("Win+Alt+F13", HotkeyModifiers.Win | HotkeyModifiers.Alt, "F13")]
    public void ParsesAndNormalizes(string text, HotkeyModifiers mods, string key)
    {
        Assert.True(Hotkey.TryParse(text, out var h));
        Assert.Equal(mods, h.Modifiers);
        Assert.Equal(key, h.Key);
        Assert.Equal(h, Hotkey.Parse(h.ToString()));
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("Ctrl+")]
    [InlineData("Hyper+K")]
    [InlineData("Ctrl+LeftShift")]
    public void RejectsBadInput(string? text) => Assert.False(Hotkey.TryParse(text, out _));

    [Fact]
    public void CanonicalOrderAndDisplay()
    {
        var h = Hotkey.Parse("Shift+Alt+Ctrl+D1")!.Value;
        Assert.Equal("Ctrl+Alt+Shift+D1", h.ToString());
        Assert.Equal("Ctrl+Alt+Shift+1", h.ToDisplayString());
        Assert.Equal("Num 5", Hotkey.Parse("NumPad5")!.Value.ToDisplayString());
    }

    [Fact]
    public void ResolveUsesDefaultsAndUserOverrides()
    {
        Assert.Equal("F5", HotkeyDefaults.Resolve(null, HotkeyAction.StartStop)!.Value.ToString());
        var user = new Dictionary<string, string> { ["StartStop"] = "Ctrl+F13", ["ToggleLog"] = "" };
        Assert.Equal("Ctrl+F13", HotkeyDefaults.Resolve(user, HotkeyAction.StartStop)!.Value.ToString());
        Assert.Null(HotkeyDefaults.Resolve(user, HotkeyAction.ToggleLog));
        Assert.Equal("Ctrl+M", HotkeyDefaults.Resolve(user, HotkeyAction.Mute)!.Value.ToString());
    }

    [Fact]
    public void EveryActionHasADistinctDefault()
    {
        var all = Enum.GetValues<HotkeyAction>().Select(a => HotkeyDefaults.Bindings[a]).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
    }
}

public class NowPlayingTests
{
    [Fact]
    public void ParsesUxPlayMetadataFile()
    {
        var np = NowPlaying.Parse("Album: Random Access Memories\nArtist: Daft Punk\nTitle: Get Lucky\nGenre: Pop\n");
        Assert.Equal("Get Lucky", np.Title);
        Assert.Equal("Daft Punk", np.Artist);
        Assert.Equal("Random Access Memories", np.Album);
    }

    [Fact]
    public void NoDataIsEmpty()
    {
        Assert.True(NowPlaying.Parse("no data\n").IsEmpty);
        Assert.True(NowPlaying.Parse(null).IsEmpty);
    }

    [Fact]
    public void FallsBackToAlbumArtist() =>
        Assert.Equal("Various", NowPlaying.Parse("Album artist: Various\r\nTitle: x").Artist);
}

public class StreamStatsTests
{
    [Fact]
    public void CollectsMultiLinePlist()
    {
        var stats = new StreamStats();
        var updates = 0;
        stats.Updated += () => updates++;
        Assert.False(stats.ProcessLine("Accepted IPv4 client on socket 8"));
        string[] lines =
        {
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>",
            "<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">",
            "<plist version=\"1.0\">", "<dict>",
            "  <key>FPS</key>", "  <real>59.94</real>",
            "  <key>droppedFrames</key>", "  <integer>2</integer>",
            "  <key>name</key>", "  <string>x</string>",
            "</dict>", "</plist>",
        };
        foreach (var l in lines) Assert.True(stats.ProcessLine(l));
        Assert.Equal(1, updates);
        Assert.Equal(59.94, stats.Fps!.Value, 2);
        Assert.Equal(2, stats.Values["droppedFrames"]);
        Assert.False(stats.Values.ContainsKey("name"));
        Assert.False(stats.ProcessLine("Connection closed on socket 8"));
    }

    [Fact]
    public void FindsFpsLikeKeys()
    {
        var stats = new StreamStats();
        foreach (var l in new[] { "<plist version=\"1.0\"><dict><key>sentFPS</key><real>30</real></dict></plist>" })
            stats.ProcessLine(l);
        Assert.Equal(30, stats.Fps);
    }
}

public class UpdateTests
{
    [Theory]
    [InlineData("v0.3.0", "0.3.0")]
    [InlineData("0.3", "0.3.0")]
    [InlineData("v1.2.3-beta.1", "1.2.3")]
    public void ParsesVersions(string text, string expected) =>
        Assert.Equal(Version.Parse(expected), AppUpdate.ParseVersion(text));

    [Fact]
    public void ReadsReleaseJsonAndDecides()
    {
        var json = """{"tag_name":"v0.4.0","html_url":"https://github.com/sabibytes/PadCast/releases/tag/v0.4.0","body":"Hi","draft":false,"prerelease":false}""";
        var r = AppUpdate.ParseRelease(json)!;
        Assert.Equal(new Version(0, 4, 0), r.Version);
        Assert.True(AppUpdate.ShouldOffer(r, new Version(0, 3, 0), ""));
        Assert.False(AppUpdate.ShouldOffer(r, new Version(0, 4, 0), ""));
        Assert.False(AppUpdate.ShouldOffer(r, new Version(0, 3, 0), "0.4.0"));
        Assert.Null(AppUpdate.ParseRelease("""{"tag_name":"v9.0.0","prerelease":true}"""));
        Assert.Null(AppUpdate.ParseRelease("not json"));
    }

    [Theory]
    [InlineData("https://github.com/sabibytes/PadCast/releases/tag/v0.4.1", true)]
    [InlineData("https://github.com/sabibytes/padcast/releases/tag/v0.4.1", true)]
    [InlineData("http://github.com/sabibytes/PadCast/releases/tag/v0.4.1", false)]
    [InlineData("https://github.com.evil.example/sabibytes/PadCast/releases/", false)]
    [InlineData("https://evil@github.com/sabibytes/PadCast/releases/", false)]
    [InlineData("https://github.com/someone/PadCast/releases/tag/v9.9.9", false)]
    [InlineData("https://github.com/sabibytes/PadCast-evil/releases/tag/v1", false)]
    [InlineData("file:///C:/Windows/System32/calc.exe", false)]
    [InlineData("calc.exe", false)]
    [InlineData(null, false)]
    public void OnlyOwnReleaseLinksAreOpened(string? url, bool ok)
    {
        Assert.Equal(ok, AppUpdate.IsOwnReleaseUrl(url));
        var json = "{\"tag_name\":\"v9.0.0\",\"html_url\":" + (url == null ? "null" : "\"" + url + "\"") + "}";
        Assert.Equal(ok ? url : AppUpdate.ReleasesPage, AppUpdate.ParseRelease(json)!.Url);
    }

    [Fact]
    public void ChecksAtMostDaily()
    {
        var now = new DateTime(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);
        Assert.True(AppUpdate.IsCheckDue(null, now));
        Assert.False(AppUpdate.IsCheckDue(now.AddHours(-3), now));
        Assert.True(AppUpdate.IsCheckDue(now.AddDays(-1), now));
    }
}

public class MarkdownTests
{
    [Fact]
    public void ParsesBlocks()
    {
        var md = "# What's new\n\nSome **bold** and `code`\ncontinues here.\n\n<!-- note -->\n" +
                 "- First [link](https://x.y)\n- Second *it*\n1. One\n\n![Shot](images/a.png)\n---\n> Tip";
        var blocks = Markdown.Parse(md);
        Assert.IsType<MdHeading>(blocks[0]);
        var p = Assert.IsType<MdParagraph>(blocks[1]);
        Assert.Contains(p.Inlines, i => i.Style == MdStyle.Bold && i.Text == "bold");
        Assert.Contains(p.Inlines, i => i.Style == MdStyle.Code && i.Text == "code");
        Assert.EndsWith("continues here.", p.Inlines[^1].Text);
        var li = Assert.IsType<MdListItem>(blocks[2]);
        Assert.Equal("https://x.y", li.Inlines.Single(i => i.Link != null).Link);
        Assert.Contains(Assert.IsType<MdListItem>(blocks[3]).Inlines, i => i.Style == MdStyle.Italic);
        Assert.True(Assert.IsType<MdListItem>(blocks[4]).Numbered);
        Assert.Equal("images/a.png", Assert.IsType<MdImage>(blocks[5]).Source);
        Assert.IsType<MdRule>(blocks[6]);
        Assert.IsType<MdQuote>(blocks[7]);
        Assert.Equal(8, blocks.Count);
    }

    [Fact]
    public void UnderscoresInsideWordsStayText()
    {
        var inl = Markdown.ParseInlines("file_name_here and _this_");
        Assert.Equal("file_name_here and ", inl[0].Text);
        Assert.Equal(MdStyle.Italic, inl[1].Style);
    }
}

public class NewArgumentsTests
{
    [Fact]
    public void RotateFlipAndMusic()
    {
        var s = new ReceiverSettings { Rotation = VideoRotation.Left, Flip = VideoFlip.Both, ShowStreamStats = true };
        var a = UxPlayArguments.Build(s, DateTime.Now, @"C:\t\cover.jpg", @"C:\t\meta.txt");
        Assert.Equal("L", a[a.IndexOf("-r") + 1]);
        Assert.Equal("I", a[a.IndexOf("-f") + 1]);
        Assert.Equal(@"C:\t\cover.jpg", a[a.IndexOf("-ca") + 1]);
        Assert.Equal(@"C:\t\meta.txt", a[a.IndexOf("-md") + 1]);
        Assert.Contains("-FPSdata", a);

        s.MusicMode = false;
        s.Rotation = VideoRotation.None;
        s.Flip = VideoFlip.None;
        a = UxPlayArguments.Build(s, DateTime.Now, "c", "m");
        Assert.DoesNotContain("-ca", a);
        Assert.DoesNotContain("-r", a);
        Assert.DoesNotContain("-f", a);
    }

    [Fact]
    public void NewSettingsDefaultsAreConservative()
    {
        var s = new ReceiverSettings();
        Assert.False(s.StartWithWindows);
        Assert.False(s.StartReceiverOnLaunch);
        Assert.False(s.ShowStreamStats);
        Assert.False(s.GlobalHotkeys);
        Assert.True(s.CheckForUpdates);
        Assert.True(s.ConnectSound);
        var copy = s.Clone(); // NaN pop-out position must survive JSON
        Assert.True(double.IsNaN(copy.PopOutLeft));
    }
}
