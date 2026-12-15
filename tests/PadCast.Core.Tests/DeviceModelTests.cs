using PadCast.Core;
using Xunit;

public class DeviceModelTests
{
    [Theory]
    [InlineData("iPad15,5", "iPad Air 13-inch (M3)")]
    [InlineData("iPad16,6", "iPad Pro 13-inch (M4)")]
    [InlineData("iPad13,18", "iPad (10th generation)")]
    [InlineData("iPhone16,2", "iPhone 15 Pro Max")]
    [InlineData("iPhone11,8", "iPhone XR")]
    [InlineData("iPad99,1", "iPad")]
    [InlineData("MacBookPro18,3", "MacBook Pro")]
    [InlineData("AppleTV14,1", "Apple TV")]
    public void KnownAndFutureModels(string id, string name) => Assert.Equal(name, DeviceModels.Name(id));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Toaster1,1")]
    public void NothingUsable(string? id) => Assert.Null(DeviceModels.Name(id));

    [Fact]
    public void DescribePrefersTheDeviceName()
    {
        Assert.Equal("Max's iPad", DeviceModels.Describe("Max's iPad", "iPad15,5"));
        Assert.Equal("iPad Air 13-inch (M3)", DeviceModels.Describe(" ", "iPad15,5"));
        Assert.Equal("iPad", DeviceModels.Describe(null, null));
    }
}
