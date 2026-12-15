using PadCast.Core;
using Xunit;

public class DeviceAccessTests
{
    private const string Id = "AA:BB:CC:DD:EE:FF";
    private static KnownDevice Dev(string id = Id) => new() { Id = id, Name = "Max's iPad", Model = "iPad15,5" };

    [Fact]
    public void AskingIsOnByDefault()
    {
        var s = new ReceiverSettings();
        Assert.True(s.AskBeforeNewDevices);
        Assert.Contains("-restrict", UxPlayArguments.Build(s, DateTime.Now));
        Assert.False(DeviceAccess.Admits(s, Id));
        Assert.False(DeviceAccess.Admits(s, null)); // no deviceID, no entry
    }

    [Fact]
    public void AllowedDeviceIsPassedAndAdmitted()
    {
        var s = new ReceiverSettings();
        DeviceAccess.Allow(s, Dev());
        var args = UxPlayArguments.Build(s, DateTime.Now);
        var i = args.IndexOf("-allow");
        Assert.Equal(Id, args[i + 1]);
        Assert.True(DeviceAccess.Admits(s, Id));
    }

    [Fact]
    public void BlockWinsAndMovesTheDevice()
    {
        var s = new ReceiverSettings { AskBeforeNewDevices = false };
        DeviceAccess.Allow(s, Dev());
        DeviceAccess.Block(s, Dev());
        Assert.Empty(s.AllowedDevices);
        Assert.Single(s.BlockedDevices);
        Assert.False(DeviceAccess.Admits(s, Id));
        Assert.True(DeviceAccess.Admits(s, "11:22:33:44:55:66"));
        var args = UxPlayArguments.Build(s, DateTime.Now);
        Assert.DoesNotContain("-restrict", args);
        Assert.Equal(Id, args[args.IndexOf("-block") + 1]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("(no")]
    [InlineData("AA:BB:CC:DD:EE")]
    [InlineData("AA:BB:CC:DD:EE:FF -n evil")]
    [InlineData("-restrict")]
    public void InvalidIdsAreNeverStoredOrPassed(string id)
    {
        var s = new ReceiverSettings();
        DeviceAccess.Allow(s, Dev(id));
        Assert.Empty(s.AllowedDevices);
        s.AllowedDevices.Add(Dev(id)); // hand-edited settings file
        Assert.DoesNotContain("-allow", UxPlayArguments.Build(s, DateTime.Now));
    }

    [Fact]
    public void RefusedDeviceIsReportedAndNeverShownAsConnecting()
    {
        var settings = new ReceiverSettings();
        var st = new ReceiverStatus { Admits = id => DeviceAccess.Admits(settings, id) };
        KnownDevice? refused = null;
        st.DeviceRefused += d => refused = d;
        st.OnProcessStarted();
        st.ProcessLine("Initialized server socket(s)");
        st.ProcessLine($"connection request from Max's iPad (iPad15,5) with deviceID = {Id}");
        Assert.Equal(ReceiverState.Waiting, st.State);
        st.ProcessLine("client connections have been restricted to those with listed deviceID,");
        Assert.NotNull(refused);
        Assert.Equal(Id, refused!.Id);
        Assert.Equal("Max's iPad", refused.Name);
        Assert.Equal("iPad15,5", refused.Model);
        Assert.Equal(ReceiverState.Waiting, st.State);
    }

    [Fact]
    public void RefusalAfterAWrongGuessGoesBackToWaiting()
    {
        var st = new ReceiverStatus(); // no prediction
        st.OnProcessStarted();
        st.ProcessLine("Initialized server socket(s)");
        st.ProcessLine($"connection request from Max's iPad (iPad15,5) with deviceID = {Id}");
        Assert.Equal(ReceiverState.Connected, st.State);
        st.ProcessLine($"*** attempt to connect by blocked client (clientID {Id}): DENIED");
        Assert.Equal(ReceiverState.Waiting, st.State);
    }

    [Fact]
    public void OldSettingsFilesGetTheSafeDefault()
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, "{\"DeviceName\":\"PadCast\"}");
        var s = ReceiverSettings.Load(path);
        File.Delete(path);
        Assert.True(s.AskBeforeNewDevices);
        Assert.Empty(s.AllowedDevices);
    }
}
