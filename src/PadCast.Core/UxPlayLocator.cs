namespace PadCast.Core;

/// <summary>Finds uxplay.exe in the usual MSYS2 install locations.</summary>
public static class UxPlayLocator
{
    public static IEnumerable<string> Candidates(string? appDirectory = null)
    {
        // The copy bundled with release builds comes first.
        if (!string.IsNullOrEmpty(appDirectory))
            yield return Path.Combine(appDirectory, UxPlayEnvironment.BundleFolder, "bin", "uxplay.exe");

        foreach (var root in new[] { @"C:\msys64", @"D:\msys64" })
        foreach (var env in new[] { "ucrt64", "mingw64", "clangarm64" })
            yield return Path.Combine(root, env, "bin", "uxplay.exe");

        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            yield return Path.Combine(dir.Trim(), "uxplay.exe");
    }

    public static string? Find(string? configuredPath, string? appDirectory = null, Func<string, bool>? exists = null)
    {
        exists ??= File.Exists;
        if (!string.IsNullOrWhiteSpace(configuredPath) && exists(configuredPath))
            return configuredPath;
        return Candidates(appDirectory).FirstOrDefault(exists);
    }
}
