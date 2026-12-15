using PadCast.Core;
using Xunit;

public class NetworkAdviceTests
{
    [Fact]
    public void GigabitEthernetIsGood()
    {
        var a = NetworkAdvice.Assess(new LinkInfo(LinkKind.Ethernet, 1000), QualityPreset.Native);
        Assert.Equal(LinkRating.Good, a.Rating);
        Assert.Equal("Ethernet, 1 Gbit/s", a.Summary);
        Assert.Null(a.Advice);
    }

    [Fact]
    public void FastEthernetIsFairAboveStandard()
    {
        Assert.Equal(LinkRating.Fair, NetworkAdvice.Assess(new LinkInfo(LinkKind.Ethernet, 100), QualityPreset.High).Rating);
        Assert.Equal(LinkRating.Good, NetworkAdvice.Assess(new LinkInfo(LinkKind.Ethernet, 100), QualityPreset.Standard).Rating);
    }

    [Fact]
    public void TenMegabitEthernetIsPoor() =>
        Assert.Equal(LinkRating.Poor, NetworkAdvice.Assess(new LinkInfo(LinkKind.Ethernet, 10), QualityPreset.Standard).Rating);

    [Fact]
    public void StrongFiveGhzIsGood()
    {
        var a = NetworkAdvice.Assess(new LinkInfo(LinkKind.WiFi, 866, 5.18, 90), QualityPreset.High);
        Assert.Equal(LinkRating.Good, a.Rating);
        Assert.Equal("Wi-Fi 5 GHz, strong signal", a.Summary);
    }

    [Fact]
    public void SixGhzIsNamed() =>
        Assert.Equal("Wi-Fi 6 GHz, strong signal",
            NetworkAdvice.Assess(new LinkInfo(LinkKind.WiFi, 1200, 6.1, 80), QualityPreset.Native).Summary);

    [Fact]
    public void TwoPointFourIsPoorForHighButFairForStandard()
    {
        var link = new LinkInfo(LinkKind.WiFi, 144, 2.437, 85);
        Assert.Equal(LinkRating.Poor, NetworkAdvice.Assess(link, QualityPreset.High).Rating);
        var std = NetworkAdvice.Assess(link, QualityPreset.Standard);
        Assert.Equal(LinkRating.Fair, std.Rating);
        Assert.Contains("5\u00A0GHz", std.Advice);
    }

    [Fact]
    public void WeakSignalIsPoorAndSuggestsStandard()
    {
        var a = NetworkAdvice.Assess(new LinkInfo(LinkKind.WiFi, 400, 5.5, 30), QualityPreset.Native);
        Assert.Equal(LinkRating.Poor, a.Rating);
        Assert.Contains("weak signal", a.Summary);
        Assert.Contains("Standard", a.Advice);
    }

    [Fact]
    public void FairSignalIsFair() =>
        Assert.Equal(LinkRating.Fair, NetworkAdvice.Assess(new LinkInfo(LinkKind.WiFi, 866, 5.2, 55), QualityPreset.High).Rating);

    [Fact]
    public void SlowWifiRateIsPoor() =>
        Assert.Equal(LinkRating.Poor, NetworkAdvice.Assess(new LinkInfo(LinkKind.WiFi, 54, 5.2, 90), QualityPreset.High).Rating);

    [Fact]
    public void NoNetworkIsPoor() =>
        Assert.Equal(LinkRating.Poor, NetworkAdvice.Assess(null, QualityPreset.Standard).Rating);

    [Theory]
    [InlineData(1080, 15)]
    [InlineData(1440, 30)]
    [InlineData(2048, 45)]
    public void CustomNeedsFollowHeight(int height, double mbps) =>
        Assert.Equal(mbps, NetworkAdvice.NeededMbps(QualityPreset.Custom, height));
}
