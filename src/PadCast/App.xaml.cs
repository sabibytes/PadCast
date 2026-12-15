using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace PadCast;

public partial class App : Application
{
    /// <summary>Where "Support PadCast" goes: channel memberships on the wh1zze YouTube channel.</summary>
    public const string SupportUrl = "https://www.youtube.com/channel/UCaa2mZRM2f2t6R8D_5FQnZw/join";

    /// <summary>Started with --screenshot (CI): no update check, no popups.</summary>
    public static bool ScreenshotMode { get; private set; }

    /// <summary>Started by Windows at sign-in (--autostart): open minimized.</summary>
    public static bool Autostarted { get; private set; }

    /// <summary>This build's version (major.minor.patch).</summary>
    public static Version Version { get; } = typeof(App).Assembly.GetName().Version is { } v
        ? new Version(v.Major, v.Minor, Math.Max(0, v.Build))
        : new Version(0, 0, 0);

    protected override void OnStartup(StartupEventArgs e)
    {
        // Started by the old version to finish an update: no main window, just swap the files.
        if (Core.UpdateInstall.ParseApplyArguments(e.Args) is { } apply)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            base.OnStartup(e);
            FinishUpdate(apply.InstallDir, apply.ProcessId);
            return;
        }

        Autostarted = e.Args.Contains(Services.Autostart.Argument);
        ScreenshotMode = e.Args.Contains("--screenshot");
        base.OnStartup(e);
        if (!ScreenshotMode) CleanUpAfterUpdate();

        // "PadCast.exe --screenshot out.png" renders the main window to a PNG and exits.
        // Used by CI to check the UI on a real Windows machine.
        var i = Array.IndexOf(e.Args, "--screenshot");
        if (i >= 0 && i + 1 < e.Args.Length)
        {
            var path = Path.GetFullPath(e.Args[i + 1]);
            Activated += OnFirstActivated;

            void OnFirstActivated(object? sender, EventArgs _)
            {
                Activated -= OnFirstActivated;
                var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                var page = Arg(e.Args, "--show") ?? "main";
                var demo = Arg(e.Args, "--demo");
                var prepared = false;
                Window? target = null;
                timer.Tick += (_, _) =>
                {
                    // First tick: fake a state and open the requested window. Next tick: take the picture.
                    if (!prepared && MainWindow is PadCast.MainWindow main)
                    {
                        prepared = true;
                        if (demo != null) main.ApplyDemo(demo);
                        if (page != "main") target = main.OpenForScreenshot(page);
                        return;
                    }
                    timer.Stop();
                    SaveScreenshot(target ?? MainWindow!, path);
                    Shutdown();
                };
                timer.Start();
            }
        }

        new MainWindow().Show();
    }

    private async void FinishUpdate(string installDir, int oldProcessId)
    {
        // The window only tells the user what's happening; the update doesn't depend on it.
        Window? window = null;
        try
        {
            window = new UpdatingWindow();
            window.Show();
        }
        catch (Exception) { window = null; }
        var error = await Services.UpdateInstaller.ApplyAsync(installDir, oldProcessId);
        window?.Close();
        if (error != null)
        {
            MessageBox.Show(
                "PadCast couldn't finish the update, so your current version stays as it was.\n\n" + error.Message +
                "\n\nYou can try again later, or download the new version from GitHub.",
                "PadCast", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        Shutdown();
    }

    /// <summary>Deletes what an update left behind (the download, the old files) once they're no longer in use.</summary>
    private static void CleanUpAfterUpdate()
    {
        var dir = Services.UpdateInstaller.InstallDir;
        if (!Core.UpdateInstall.IsComplete(dir)) return;
        Task.Run(async () =>
        {
            // The program that installed this version may still be closing.
            await Task.Delay(TimeSpan.FromSeconds(5));
            Core.UpdateInstall.CleanUp(dir);
        });
    }

    private static string? Arg(string[] args, string name) =>
        Array.IndexOf(args, name) is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : null;

    private static void SaveScreenshot(Window window, string path)
    {
        // Render the window's content (the native title bar and embedded video aren't included).
        var content = (FrameworkElement)window.Content;
        var dpi = VisualTreeHelper.GetDpi(window);
        var bitmap = new RenderTargetBitmap(
            (int)Math.Ceiling(content.ActualWidth * dpi.DpiScaleX),
            (int)Math.Ceiling(content.ActualHeight * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(window.Background, null, new Rect(0, 0, content.ActualWidth, content.ActualHeight));
            dc.DrawRectangle(new VisualBrush(content), null, new Rect(0, 0, content.ActualWidth, content.ActualHeight));
        }
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var file = File.Create(path);
        encoder.Save(file);
    }
}
