using PadCast.Core;
using Xunit;

public class ArgumentsTests
{
    private static readonly DateTime Now = new(2026, 12, 14, 15, 30, 5);

    [Fact]
    public void Defaults_UseHevc1440p60_LowLatency_D3D12_FixedPorts_Restricted()
    {
        var args = UxPlayArguments.Build(new ReceiverSettings(), Now);
        Assert.Equal(new[]
        {
            "-n", "PadCast", "-nh", "-h265", "-s", "2560x1440@60", "-fps", "60",
            "-vsync", "no", "-as", "wasapisink", "-vs", "d3d12videosink", "-p", "-restrict",
        }, args);
    }

    [Fact]
    public void Native_RequestsIpadPanelHeight()
    {
        var args = UxPlayArguments.Build(new ReceiverSettings { Quality = QualityPreset.Native }, Now);
        Assert.Contains("2732x2048@60", args);
        Assert.Contains("-h265", args);
    }

    [Fact]
    public void Standard_IsH264()
    {
        var args = UxPlayArguments.Build(new ReceiverSettings { Quality = QualityPreset.Standard }, Now);
        Assert.DoesNotContain("-h265", args);
        Assert.Contains("1920x1080@60", args);
    }

    [Fact]
    public void Recording_UsesTimestampedPathAsSingleArgument()
    {
        var s = new ReceiverSettings { RecordToMp4 = true, RecordingFolder = "/My Videos" };
        var args = UxPlayArguments.Build(s, Now);
        var i = args.IndexOf("-mp4");
        Assert.Equal(Path.Combine("/My Videos", "PadCast_2026-12-14_15-30-05"), args[i + 1]);
    }

    [Fact]
    public void ObsOutput_ReplacesVideoSink()
    {
        var s = new ReceiverSettings { ObsRtpOutput = true, ObsRtpPort = 5555 };
        var args = UxPlayArguments.Build(s, Now);
        Assert.DoesNotContain("-vs", args);
        Assert.Contains("config-interval=1 ! udpsink host=127.0.0.1 port=5555", args);
        Assert.Contains("H265", UxPlayArguments.ObsPipeline(s));
    }

    [Fact]
    public void AudioOff_And_Pin_And_Extra()
    {
        var s = new ReceiverSettings { AudioEnabled = false, Pin = "1234", ExtraArguments = "-reset 0 -vd \"avdec_h264 max-threads=4\"" };
        var args = UxPlayArguments.Build(s, Now);
        Assert.Equal("0", args[args.IndexOf("-as") + 1]);
        Assert.Equal("1234", args[args.IndexOf("-pin") + 1]);
        Assert.Equal(new[] { "-reset", "0", "-vd", "avdec_h264 max-threads=4" }, args.TakeLast(4));
    }

    [Theory]
    [InlineData("1234", true)]
    [InlineData("0000", false)]
    [InlineData("123", false)]
    [InlineData("12a4", false)]
    public void PinValidation(string pin, bool ok) => Assert.Equal(ok, UxPlayArguments.IsValidPin(pin));

    [Fact]
    public void Validate_ReportsProblems()
    {
        var s = new ReceiverSettings { DeviceName = " ", Pin = "12", RecordToMp4 = true, Quality = QualityPreset.Custom, CustomFps = 0 };
        Assert.Equal(4, UxPlayArguments.Validate(s).Count);
        Assert.Empty(UxPlayArguments.Validate(new ReceiverSettings()));
    }

    [Fact]
    public void SettingsRoundTrip()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        new ReceiverSettings { DeviceName = "wh1zze", Quality = QualityPreset.Native }.Save(path);
        var loaded = ReceiverSettings.Load(path);
        Assert.Equal("wh1zze", loaded.DeviceName);
        Assert.Equal(QualityPreset.Native, loaded.Quality);
        File.WriteAllText(path, "{ broken");
        Assert.Equal("PadCast", ReceiverSettings.Load(path).DeviceName);
        File.Delete(path);
    }

    [Fact]
    public void Locator_PrefersConfiguredPath_ThenMsys2()
    {
        Assert.Equal("x", UxPlayLocator.Find("x", exists: p => p == "x"));
        var expected = Path.Combine(@"C:\msys64", "ucrt64", "bin", "uxplay.exe");
        Assert.Equal(expected, UxPlayLocator.Find("", exists: p => p == expected));
    }
}

public class EnvironmentTests
{
    private static readonly string App = Path.Combine(Path.GetTempPath(), "PadCastApp");

    [Fact]
    public void Bundled_UsesOnlyOwnPlugins_AndOwnRegistry()
    {
        var exe = Path.Combine(App, "uxplay", "bin", "uxplay.exe");
        Assert.True(UxPlayEnvironment.IsBundled(exe, App));
        var env = UxPlayEnvironment.For(exe, App, "/cache", "/somewhere/else");

        Assert.Equal(Path.Combine(App, "uxplay", "lib", "gstreamer-1.0"), env["GST_PLUGIN_SYSTEM_PATH_1_0"]);
        Assert.Null(env["GST_PLUGIN_PATH"]);
        Assert.Equal(Path.Combine("/cache", "gstreamer-registry.bin"), env["GST_REGISTRY_1_0"]);
        Assert.Equal(Path.Combine(App, "uxplay", "lib", "gio", "modules"), env["GIO_MODULE_DIR"]);
        Assert.StartsWith(Path.Combine(App, "uxplay", "bin"), env["PATH"]);
        Assert.DoesNotContain("/somewhere/else", env["PATH"]);
        Assert.Equal(Path.Combine(App, "uxplay", "libexec", "gstreamer-1.0", "gst-plugin-scanner.exe"), env["GST_PLUGIN_SCANNER"]);
    }

    [Fact]
    public void Msys2_KeepsUserPath()
    {
        var exe = Path.Combine("/msys64", "ucrt64", "bin", "uxplay.exe");
        Assert.False(UxPlayEnvironment.IsBundled(exe, App));
        var env = UxPlayEnvironment.For(exe, App, "/cache", "/usr/bin", _ => true);
        Assert.EndsWith("/usr/bin", env["PATH"]);
        Assert.Equal(Path.GetFullPath(Path.Combine("/msys64", "ucrt64", "lib", "gstreamer-1.0")), env["GST_PLUGIN_PATH"]);
        Assert.False(env.ContainsKey("GST_REGISTRY"));
    }

    [Fact]
    public void Locator_PrefersBundledCopy()
    {
        var bundled = Path.Combine(App, "uxplay", "bin", "uxplay.exe");
        Assert.Equal(bundled, UxPlayLocator.Find("", App, p => true));
    }

    [Fact]
    public void AirPlayVideoAddsHlsWithLanguages()
    {
        var args = UxPlayArguments.Build(new ReceiverSettings { AirPlayVideo = true }, DateTime.Now);
        var i = args.IndexOf("-hls");
        Assert.True(i >= 0);
        Assert.Equal("-lang", args[i + 1]);
        Assert.DoesNotContain("-hls", UxPlayArguments.Build(new ReceiverSettings { AirPlayVideo = true, ObsRtpOutput = true }, DateTime.Now));
        Assert.DoesNotContain("-hls", UxPlayArguments.Build(new ReceiverSettings(), DateTime.Now));
    }

    [Fact]
    public void VideoLanguagesFollowWindows()
    {
        Assert.Equal("de-DE:de:en", UxPlayArguments.VideoLanguages(new System.Globalization.CultureInfo("de-DE")));
        Assert.Equal("en-US:en", UxPlayArguments.VideoLanguages(new System.Globalization.CultureInfo("en-US")));
        Assert.Equal("en", UxPlayArguments.VideoLanguages(System.Globalization.CultureInfo.InvariantCulture));
    }
}
