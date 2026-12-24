using PadCast.Core;
using Xunit;

public class DiagnosticsTests
{
    private static ReceiverSettings Sample()
    {
        var s = new ReceiverSettings { Pin = "4821", DeviceName = "Max's Gaming PC" };
        DeviceAccess.Allow(s, new KnownDevice { Id = "4A:1F:9C:20:B3:7E", Name = "Max's iPad", Model = "iPad15,5" });
        return s;
    }

    [Fact]
    public void SettingsJsonHidesPersonalValues()
    {
        var json = Diagnostics.SettingsJson(Sample());
        Assert.DoesNotContain("4821", json);
        Assert.DoesNotMatch("Max(?!imized)", json); // the name, not "WindowMaximized"
        Assert.DoesNotContain("4A:1F", json);
        Assert.Contains("iPad15,5", json);
        Assert.Contains("[hidden]", json);
    }

    [Fact]
    public void SettingsJsonLeavesTheOriginalAlone()
    {
        var s = Sample();
        Diagnostics.SettingsJson(s);
        Assert.Equal("4821", s.Pin);
        Assert.Equal("Max's iPad", s.AllowedDevices[0].Name);
    }

    [Fact]
    public void EmptyPinStaysEmpty() =>
        Assert.Contains("\"Pin\": \"\"", Diagnostics.SettingsJson(new ReceiverSettings()));

    [Fact]
    public void RedactsLogLines()
    {
        var s = Sample();
        var secrets = Diagnostics.SecretsFrom(s, "DESKTOP-AB12", "max");
        var log = string.Join("\n",
            "12:00:04  connection request from Someone Else's iPad (iPad15,5) with deviceID = 4A:1F:9C:20:B3:7E",
            "> uxplay.exe -n Max's Gaming PC -pin 4821 -s 2560x1920@60",
            "Started recording to: C:\\Users\\max\\Videos\\PadCast\\padcast.1.H265.AAC.mp4",
            "Accepted 192.168.1.23 on DESKTOP-AB12, fe80::1c2b:3aff:fe4d:5e6f",
            "Max's iPad is allowed");
        var r = Diagnostics.Redact(log, secrets);
        Assert.DoesNotContain("4821", r);
        Assert.DoesNotContain("Someone Else", r);
        Assert.DoesNotContain("4A:1F", r);
        Assert.DoesNotContain("192.168", r);
        Assert.DoesNotContain("DESKTOP-AB12", r);
        Assert.DoesNotContain("fe80", r);
        Assert.DoesNotContain("Max", r, StringComparison.OrdinalIgnoreCase);
        // What helps stays.
        Assert.Contains("12:00:04", r);
        Assert.Contains("iPad15,5", r);
        Assert.Contains("2560x1920@60", r);
        Assert.Contains("padcast.1.H265.AAC.mp4", r);
    }

    [Fact]
    public void PinIsNotTakenOutOfOtherNumbers()
    {
        var r = Diagnostics.Redact("frame 48210 at 14821 ms, pin 4821", new[] { "4821" });
        Assert.Equal("frame 48210 at 14821 ms, pin [hidden]", r);
    }

    [Fact]
    public void NamesAreWholeWords() =>
        Assert.Equal("[hidden] set maximum", Diagnostics.Redact("max set maximum", new[] { "max" }));

    [Fact]
    public void TimesAreNotMistakenForAddresses() =>
        Assert.Equal("12:00:01  started", Diagnostics.Redact("12:00:01  started", Array.Empty<string>()));
}
