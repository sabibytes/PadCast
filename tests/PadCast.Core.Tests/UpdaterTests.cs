using PadCast.Core;
using Xunit;

public class UpdatePackageTests
{
    private const string Zip = "https://github.com/sabibytes/PadCast/releases/download/v0.6.0/PadCast-0.6.0-win-x64.zip";

    private static string Release(string zipUrl, string sumUrl, string zipName = "PadCast-0.6.0-win-x64.zip") => $$"""
        {"tag_name":"v0.6.0","html_url":"https://github.com/sabibytes/PadCast/releases/tag/v0.6.0","body":"",
         "assets":[
           {"name":"{{zipName}}","size":143003683,"browser_download_url":"{{zipUrl}}"},
           {"name":"{{zipName}}.sha256","size":91,"browser_download_url":"{{sumUrl}}"}]}
        """;

    [Fact]
    public void FindsTheZipAndChecksum()
    {
        var r = AppUpdate.ParseRelease(Release(Zip, Zip + ".sha256"))!;
        Assert.NotNull(r.Package);
        Assert.Equal("PadCast-0.6.0-win-x64.zip", r.Package!.Name);
        Assert.Equal(Zip, r.Package.Url);
        Assert.Equal(Zip + ".sha256", r.Package.ChecksumUrl);
        Assert.Equal(143003683, r.Package.Size);
    }

    [Theory]
    [InlineData("https://evil.example/PadCast-0.6.0-win-x64.zip")]
    [InlineData("http://github.com/sabibytes/PadCast/releases/download/v0.6.0/PadCast-0.6.0-win-x64.zip")]
    [InlineData("https://github.com/someone/PadCast/releases/download/v0.6.0/PadCast-0.6.0-win-x64.zip")]
    [InlineData("https://github.com/sabibytes/PadCast/releases/download/v0.5.0/PadCast-0.6.0-win-x64.zip")]
    [InlineData("https://github.com/sabibytes/PadCast/releases/download/v0.6.0/../../x/PadCast-0.6.0-win-x64.zip")]
    [InlineData("https://github.com/sabibytes/PadCast/releases/download/v0.6.0/PadCast-0.6.0-win-x64.zip?x=1")]
    public void RefusesForeignDownloads(string url)
    {
        Assert.Null(AppUpdate.ParseRelease(Release(url, Zip + ".sha256"))!.Package);
    }

    [Fact]
    public void NeedsBothFilesWithTheExpectedName()
    {
        Assert.Null(AppUpdate.ParseRelease(Release(Zip, "https://evil.example/x.sha256"))!.Package);
        var other = Zip.Replace("0.6.0-win", "0.5.9-win");
        Assert.Null(AppUpdate.ParseRelease(Release(other, other + ".sha256", "PadCast-0.5.9-win-x64.zip"))!.Package);
        Assert.Null(AppUpdate.ParseRelease("""{"tag_name":"v0.6.0"}""")!.Package);
    }

    [Fact]
    public void ReadsChecksumFiles()
    {
        var hash = new string('a', 60) + "B0c9";
        Assert.Equal(hash.ToLowerInvariant(), AppUpdate.ParseChecksum(hash + " *PadCast-0.6.0-win-x64.zip", "PadCast-0.6.0-win-x64.zip"));
        Assert.Equal(hash.ToLowerInvariant(), AppUpdate.ParseChecksum(hash + "\r\n", "x.zip"));
        Assert.Null(AppUpdate.ParseChecksum(hash + " *other.zip", "PadCast-0.6.0-win-x64.zip"));
        Assert.Null(AppUpdate.ParseChecksum("abc *x.zip", "x.zip"));
        Assert.Null(AppUpdate.ParseChecksum(new string('g', 64), "x.zip"));
        Assert.Null(AppUpdate.ParseChecksum("", "x.zip"));
    }
}

public class UpdateInstallTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "padcast-test-" + Guid.NewGuid().ToString("N"));
    private string Install => Path.Combine(_root, "PadCast");
    private string New => Path.Combine(UpdateInstall.StagingDir(Install, new Version(0, 6, 0)), "PadCast");
    private string Backup => Path.Combine(Install, UpdateInstall.BackupPrefix + "0.5.1");

    public UpdateInstallTests()
    {
        Write(Install, "PadCast.exe", "old exe");
        Write(Install, "README.txt", "old readme");
        Write(Install, @"uxplay/bin/uxplay.exe", "old uxplay");
        Write(Install, @"uxplay/old-only.dll", "gone after update");
        Write(Install, "my notes.txt", "the user's own file");
        Write(New, "PadCast.exe", "new exe");
        Write(New, "README.txt", "new readme");
        Write(New, "NEW.txt", "new file");
        Write(New, @"uxplay/bin/uxplay.exe", "new uxplay");
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private static void Write(string dir, string name, string text)
    {
        var path = Path.Combine(dir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private string Read(string name) => File.ReadAllText(Path.Combine(Install, name));

    [Fact]
    public void ReplacesTheReleaseFilesAndKeepsTheUsersOwn()
    {
        UpdateInstall.Swap(New, Install, Backup);
        Assert.Equal("new exe", Read("PadCast.exe"));
        Assert.Equal("new readme", Read("README.txt"));
        Assert.Equal("new file", Read("NEW.txt"));
        Assert.Equal("new uxplay", Read("uxplay/bin/uxplay.exe"));
        Assert.False(File.Exists(Path.Combine(Install, "uxplay/old-only.dll")));
        Assert.Equal("the user's own file", Read("my notes.txt"));
        Assert.Equal("old exe", File.ReadAllText(Path.Combine(Backup, "PadCast.exe")));

        UpdateInstall.CleanUp(Install);
        Assert.Empty(Directory.GetDirectories(Install).Where(d => Path.GetFileName(d).StartsWith('.')));
        Assert.Equal("new uxplay", Read("uxplay/bin/uxplay.exe"));
    }

    [Fact]
    public void PutsEverythingBackWhenItFails()
    {
        // Something in the way in the backup folder makes it fail after PadCast.exe was already moved.
        Directory.CreateDirectory(Path.Combine(Backup, "README.txt"));
        Assert.ThrowsAny<IOException>(() => UpdateInstall.Swap(New, Install, Backup));
        Assert.Equal("old exe", Read("PadCast.exe"));
        Assert.Equal("old readme", Read("README.txt"));
        Assert.Equal("old uxplay", Read("uxplay/bin/uxplay.exe"));
        Assert.True(File.Exists(Path.Combine(Install, "uxplay/old-only.dll")));
        Assert.False(File.Exists(Path.Combine(Install, "NEW.txt")));
        // The download is still complete, so a second try can work.
        Assert.True(File.Exists(Path.Combine(New, "uxplay/bin/uxplay.exe")));

        Directory.Delete(Backup, true);
        UpdateInstall.Swap(New, Install, Backup);
        Assert.Equal("new exe", Read("PadCast.exe"));
    }

    [Fact]
    public void RefusesADownloadWithoutTheApp()
    {
        File.Delete(Path.Combine(New, "PadCast.exe"));
        Assert.Throws<InvalidOperationException>(() => UpdateInstall.Swap(New, Install, Backup));
        Assert.Equal("old exe", Read("PadCast.exe"));
    }

    [Fact]
    public void CleanUpKeepsWhatIsAskedFor()
    {
        var staging = UpdateInstall.StagingDir(Install, new Version(0, 6, 0));
        Directory.CreateDirectory(Backup);
        UpdateInstall.CleanUp(Install, keep: staging);
        Assert.True(Directory.Exists(staging));
        Assert.False(Directory.Exists(Backup));
        Assert.True(Directory.Exists(Path.Combine(Install, "uxplay")));
    }

    [Fact]
    public void KeepsOldFilesWhileTheAppIsIncomplete()
    {
        Directory.CreateDirectory(Backup);
        File.Delete(Path.Combine(Install, "uxplay/bin/uxplay.exe"));
        UpdateInstall.CleanUp(Install);
        Assert.True(Directory.Exists(Backup));
        Assert.False(Directory.Exists(UpdateInstall.StagingDir(Install, new Version(0, 6, 0))));
    }

    [Fact]
    public void ApplyArgumentsRoundTrip()
    {
        var args = UpdateInstall.ApplyArguments(Install, 4242);
        Assert.Equal((Install, 4242), UpdateInstall.ParseApplyArguments(args));
        Assert.Null(UpdateInstall.ParseApplyArguments(new[] { "--apply-update", "relative\\dir", "1" }));
        Assert.Null(UpdateInstall.ParseApplyArguments(new[] { "--apply-update", Install, "-1" }));
        Assert.Null(UpdateInstall.ParseApplyArguments(new[] { "--autostart" }));
    }
}
