using PadCast.Core;
using Xunit;

public class ReceiverNameTests
{
    [Theory]
    [InlineData("Sebastian Müller", "sebas", "DESKTOP-7F3K2Q", "Sebastian's PadCast")]
    [InlineData(null, "lena", "DESKTOP-1", "Lena's PadCast")]
    [InlineData("", "lena.schmidt", "X", "Lena's PadCast")]
    [InlineData("Lukas", "x", "X", "Lukas' PadCast")]
    [InlineData(null, "Admin", "DESKTOP-7F3K2Q", "PadCast 3K2Q")]
    [InlineData(null, "user1", "LAPTOP-AB12", "PadCast AB12")]
    [InlineData(null, null, "", "PadCast")]
    public void Suggests(string? display, string? user, string machine, string expected)
    {
        Assert.Equal(expected, ReceiverName.Suggest(display, user, machine));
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
