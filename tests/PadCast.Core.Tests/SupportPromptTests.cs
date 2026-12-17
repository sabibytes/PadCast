using PadCast.Core;
using Xunit;

namespace PadCast.Core.Tests;

public class SupportPromptTests
{
    [Fact]
    public void ShowsOnceAfterTenRealSessions()
    {
        var s = new ReceiverSettings();
        for (var i = 0; i < SupportPrompt.SessionsBeforeAsking - 1; i++)
            Assert.False(SupportPrompt.SessionEnded(s, TimeSpan.FromMinutes(5)));
        Assert.True(SupportPrompt.SessionEnded(s, TimeSpan.FromMinutes(5)));
        Assert.True(s.SupportPromptShown);
        Assert.False(SupportPrompt.SessionEnded(s, TimeSpan.FromMinutes(5)));
    }

    [Fact]
    public void ShortConnectionsDontCount()
    {
        var s = new ReceiverSettings();
        for (var i = 0; i < 50; i++) Assert.False(SupportPrompt.SessionEnded(s, TimeSpan.FromSeconds(30)));
        Assert.Equal(0, s.MirrorSessions);
    }

    [Fact]
    public void CountSurvivesSaving()
    {
        var s = new ReceiverSettings { MirrorSessions = 7 };
        var copy = s.Clone();
        Assert.Equal(7, copy.MirrorSessions);
        Assert.False(copy.SupportPromptShown);
    }
}
