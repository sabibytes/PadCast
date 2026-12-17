using PadCast.Core;
using Xunit;

public class ReceiverNameTests
{
    [Theory]
    [InlineData("DESKTOP-7F3K2Q", "PadCast 3K2Q")]
    [InlineData("LAPTOP-AB12CD3E", "PadCast CD3E")]
    [InlineData("Gaming-PC", "PadCast on Gaming-PC")]
    [InlineData("Wohnzimmer", "PadCast on Wohnzimmer")]
    [InlineData("a-very-long-name-for-a-computer", "PadCast UTER")]
    [InlineData("", "PadCast")]
    [InlineData(null, "PadCast")]
    public void SuggestsFromThePcNeverThePerson(string? host, string expected)
    {
        Assert.Equal(expected, ReceiverName.Suggest(host));
    }

    [Theory]
    [InlineData("Sebastian's PadCast", "Sebastian Müller", "sebas", true)]
    [InlineData("Lena's PadCast", null, "lena.schmidt", true)]
    [InlineData("Lukas' PadCast", "Lukas", "x", true)]
    [InlineData("Lena's iPad screen", null, "lena", false)]
    [InlineData("PadCast 3K2Q", null, "Admin", false)]
    [InlineData("Max's PadCast", "Lena", "lena", false)]
    public void RecognisesTheOldPersonalDefault(string name, string? display, string? user, bool old)
    {
        Assert.Equal(old, ReceiverName.IsOldPersonalName(name, display, user));
    }

    [Fact]
    public void ClashLineIsRecognised()
    {
        var s = new ReceiverStatus();
        string? clash = null;
        s.NameClash += n => clash = n;
        s.ProcessLine("PadCast: another receiver on the network is also called \"PadCast\"");
        Assert.Equal("PadCast", clash);
    }
}
