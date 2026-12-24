using PadCast.Core;
using Xunit;

namespace PadCast.Core.Tests;

public class SettingsFileTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("padcast-settings").FullName;
    private string File_ => Path.Combine(_dir, "settings.json");

    public void Dispose() => Directory.Delete(_dir, true);

    [Theory]
    [InlineData("")]
    [InlineData("{ \"DeviceName\": \"Des")]
    [InlineData("null")]
    public void DamagedFileFallsBackToThePreviousSave(string damaged)
    {
        new ReceiverSettings { DeviceName = "First" }.Save(File_);
        new ReceiverSettings { DeviceName = "Second" }.Save(File_);
        File.WriteAllText(File_, damaged);
        var s = ReceiverSettings.Load(File_);
        Assert.Equal("First", s.DeviceName);

        // Saving over the damaged file must not make it the backup.
        s.Save(File_);
        File.WriteAllText(File_, damaged);
        Assert.Equal("First", ReceiverSettings.Load(File_).DeviceName);
    }

    [Fact]
    public void DefaultsWhenNothingIsReadable()
    {
        Assert.Equal("PadCast", ReceiverSettings.Load(File_).DeviceName);
        File.WriteAllText(File_, "broken");
        Assert.Equal("PadCast", ReceiverSettings.Load(File_).DeviceName);
    }

    [Fact]
    public void KeepsTheWindowPlacementAndLeavesNoTempFile()
    {
        new ReceiverSettings { WindowLeft = -1200, WindowWidth = 900, WindowMaximized = true }.Save(File_);
        var s = ReceiverSettings.Load(File_);
        Assert.Equal((-1200, 900, true), (s.WindowLeft, s.WindowWidth, s.WindowMaximized));
        Assert.True(double.IsNaN(s.WindowTop));
        Assert.True(s.KeepAwake);
        Assert.Equal([File_], Directory.GetFiles(_dir));
    }
}
