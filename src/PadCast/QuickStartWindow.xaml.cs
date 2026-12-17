using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using PadCast.Core;
using PadCast.Interop;
using PadCast.Services;

namespace PadCast;

/// <summary>
/// First-run guide: name the PC, fix the Windows settings that hide it, connect the iPad, a few tips.
/// Opens by itself once on a new install; again from Settings > About.
/// </summary>
public partial class QuickStartWindow : Window
{
    /// <summary>What the guide needs from the main window. The main window does the actual work.</summary>
    public interface IHost
    {
        string DeviceName { get; }
        /// <summary>The name iPads list, e.g. "PadCast on Gaming-PC" or "PadCast 3K2Q@DESKTOP-7F3K2Q".</summary>
        string ShownName(string deviceName);
        /// <summary>Saves the new name; restarts a running receiver so iPads see it.</summary>
        void Rename(string deviceName);
        string? UxPlayPath { get; }
        void MarkFirewallHandled(string uxplayPath);
        /// <summary>Rates this PC's network link for the chosen quality.</summary>
        LinkAdvice AssessLink(LinkInfo? link);
        ReceiverStatus Status { get; }
        bool IsRunning { get; }
        void StartReceiver();
        /// <summary>A device that was refused and is waiting for Allow or Block.</summary>
        KnownDevice? PendingDevice { get; }
        event Action? PendingDeviceChanged;
        void AllowPendingDevice();
        void BlockPendingDevice();
        string KeyName(HotkeyAction action);
    }

    private readonly IHost _host;
    private readonly FrameworkElement[] _pages;
    private int _page;
    private KnownDevice? _allowed;
    private bool _checking;
    /// <summary>Set by the screenshot demo: shows fixed states instead of checking this PC.</summary>
    private bool _frozen;

    private static readonly string[] Titles = { "Name this PC", "Check this PC", "Connect your iPad", "Tips" };

    public QuickStartWindow(IHost host)
    {
        InitializeComponent();
        _host = host;
        _pages = new FrameworkElement[] { PageName, PageChecks, PageConnect, PageDone };
        SourceInitialized += (_, _) => Native.UseDarkTitleBar(new WindowInteropHelper(this).Handle);
        NameBox.Text = host.DeviceName;
        UpdateNameHint();

        _host.Status.Changed += OnReceiverChanged;
        _host.PendingDeviceChanged += OnReceiverChanged;
        Closed += (_, _) =>
        {
            _host.Status.Changed -= OnReceiverChanged;
            _host.PendingDeviceChanged -= OnReceiverChanged;
        };

        KeyStartStop.Text = KeyOrDash(HotkeyAction.StartStop);
        KeyCleanView.Text = KeyOrDash(HotkeyAction.CleanView);
        KeyPopOut.Text = KeyOrDash(HotkeyAction.PopOut);
        Loaded += (_, _) =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
        };
        ShowPage(0);
    }

    private string KeyOrDash(HotkeyAction action) => _host.KeyName(action) is { Length: > 0 } k ? k : "–";

    // ================= Paging =================

    private void ShowPage(int page)
    {
        _page = page;
        for (var i = 0; i < _pages.Length; i++)
            _pages[i].Visibility = i == page ? Visibility.Visible : Visibility.Collapsed;
        var dots = new[] { Dot1, Dot2, Dot3, Dot4 };
        for (var i = 0; i < dots.Length; i++)
            dots[i].Background = (Brush)FindResource(i <= page ? "Accent" : "LineStrong");
        StepText.Text = $"Step {page + 1} of {_pages.Length}: {Titles[page]}";
        BackButton.Visibility = page == 0 ? Visibility.Hidden : Visibility.Visible;
        NextButton.Content = page == _pages.Length - 1 ? "Done" : "Next";
        EmphasizeNext(page != 2);
        SkipButton.Visibility = page == _pages.Length - 1 ? Visibility.Hidden : Visibility.Visible;

        if (_frozen) return;
        if (page == 1) RunChecks();
        if (page == 2)
        {
            ConnectName.Text = _host.ShownName(_host.DeviceName);
            if (!_host.IsRunning && _host.UxPlayPath != null) _host.StartReceiver();
            UpdateLive();
        }
    }

    private void EmphasizeNext(bool on)
    {
        NextButton.Style = (Style)FindResource(on ? "AccentButton" : typeof(Button));
        NextButton.Padding = on ? new Thickness(16, 9, 16, 9) : new Thickness(14, 8, 14, 8);
        NextButton.HorizontalContentAlignment = HorizontalAlignment.Center;
    }

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        if (_page == 0 && !ApplyName()) return;
        if (_page == _pages.Length - 1)
        {
            DialogResult = true;
            return;
        }
        ShowPage(_page + 1);
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        if (_page > 0) ShowPage(_page - 1);
    }

    private void Skip_Click(object sender, RoutedEventArgs e) => Close();

    // ================= 1. Name =================

    private void NameBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (NameHint == null) return;
        NameError.Visibility = Visibility.Collapsed;
        UpdateNameHint();
    }

    private void UpdateNameHint()
    {
        var name = NameBox.Text.Trim();
        PreviewName.Text = name.Length == 0 ? " " : _host.ShownName(name);
        NameHint.Text = name.Length == 0
            ? "This is what your iPad lists under Screen Mirroring."
            : "If you use PadCast on more than one PC, give each its own name.";
    }

    private bool ApplyName()
    {
        var name = NameBox.Text.Trim();
        if (name.Length == 0)
        {
            NameError.Visibility = Visibility.Visible;
            NameBox.Focus();
            return false;
        }
        if (name != _host.DeviceName) _host.Rename(name);
        return true;
    }

    // ================= 2. Checks =================

    private sealed record CheckState(CheckResult Result, string Title, string Text, string? Action = null);

    private async void RunChecks()
    {
        if (_checking) return;
        _checking = true;
        RecheckButton.IsEnabled = false;
        foreach (var (title, text, mark, glyph, button) in Rows())
            SetRow(new CheckState(CheckResult.Unknown, title.Text, "Checking…"), title, text, mark, glyph, button);

        var exe = _host.UxPlayPath;
        var (firewall, networks, link) = await Task.Run(() =>
            (exe == null ? CheckResult.Unknown : SystemChecks.FirewallRule(exe),
             SystemChecks.ConnectedNetworks(),
             NetworkProbe.Probe()));
        // The guide covers the firewall, so the main window shouldn't ask about it again on start.
        if (exe != null) _host.MarkFirewallHandled(exe);
        ShowChecks(FirewallState(firewall, exe), NetworkState(networks), LinkState(_host.AssessLink(link), link is { Kind: not LinkKind.None }));
        RecheckButton.IsEnabled = true;
        _checking = false;
    }

    private IEnumerable<(TextBlock, TextBlock, Border, TextBlock, Button?)> Rows()
    {
        yield return (FirewallTitle, FirewallText, FirewallMark, FirewallGlyph, FirewallButton);
        yield return (NetworkTitle, NetworkText, NetworkMark, NetworkGlyph, NetworkButton);
        yield return (LinkTitle, LinkText, LinkMark, LinkGlyph, null);
    }

    private void ShowChecks(CheckState firewall, CheckState network, CheckState link)
    {
        SetRow(firewall, FirewallTitle, FirewallText, FirewallMark, FirewallGlyph, FirewallButton);
        SetRow(network, NetworkTitle, NetworkText, NetworkMark, NetworkGlyph, NetworkButton);
        SetRow(link, LinkTitle, LinkText, LinkMark, LinkGlyph, null);
    }

    private static CheckState FirewallState(CheckResult r, string? exe) => (r, exe) switch
    {
        (_, null) => new(CheckResult.Problem, "UxPlay is missing",
            "PadCast's receiver isn't next to PadCast.exe. Download the full PadCast release from GitHub."),
        (CheckResult.Ok, _) => new(CheckResult.Ok, "Windows Firewall lets your iPad in", "PadCast is allowed on private networks."),
        (CheckResult.Problem, _) => new(CheckResult.Problem, "Windows Firewall blocks your iPad",
            "Allow PadCast so your iPad can connect. Windows asks for administrator permission.", "Allow"),
        _ => new(CheckResult.Unknown, "Couldn't check Windows Firewall",
            "If your iPad can't connect, allow PadCast here. Windows asks for administrator permission.", "Allow"),
    };

    private static CheckState NetworkState(IReadOnlyList<ConnectedNetwork>? networks)
    {
        if (networks == null)
            return new(CheckResult.Unknown, "Couldn't check the network type",
                "In Windows Settings > Network & internet, set your network to Private.", "Open settings");
        if (networks.Count == 0)
            return new(CheckResult.Problem, "This PC isn't on a network",
                "Connect it to the same Wi-Fi or network as your iPad.");
        var publicOnes = networks.Where(n => n.Category == NetworkCategory.Public).ToList();
        if (publicOnes.Count == 0)
        {
            var name = networks[0].Name;
            return new(CheckResult.Ok, networks.Count == 1 ? $"“{name}” is a private network" : "Your networks are private",
                "Devices on it can find this PC.");
        }
        var label = publicOnes.Count == 1 ? $"“{publicOnes[0].Name}” is set to Public" : "Your network is set to Public";
        return new(CheckResult.Problem, label,
            "Windows hides this PC on public networks. Make it private only if you trust the network, like your home Wi-Fi.",
            "Make private");
    }

    // A slow link still connects, so only "no network" is a problem; the rest is advice.
    private static CheckState LinkState(LinkAdvice a, bool connected = true) => new(
        a.Rating == LinkRating.Good ? CheckResult.Ok : connected ? CheckResult.Unknown : CheckResult.Problem,
        a.Summary,
        a.Advice ?? "Fast enough for the best quality.");

    private void SetRow(CheckState s, TextBlock title, TextBlock text, Border mark, TextBlock glyph, Button? button)
    {
        title.Text = s.Title;
        text.Text = s.Text;
        SetMark(mark, glyph, s.Text == "Checking…" ? Mark.Busy : s.Result switch
        {
            CheckResult.Ok => Mark.Good,
            CheckResult.Problem => Mark.Bad,
            _ => Mark.Warn,
        });
        if (button == null) return;
        button.Content = s.Action;
        button.Visibility = s.Action != null ? Visibility.Visible : Visibility.Collapsed;
    }

    private enum Mark { Busy, Waiting, Good, Warn, Bad }

    /// <summary>A solid status circle: green tick, amber "!", red cross. Busy and waiting stay quiet.</summary>
    private void SetMark(Border mark, TextBlock glyph, Mark kind)
    {
        (glyph.Text, var fg, var bg) = kind switch
        {
            Mark.Good => ("\uE73E", "Bg", "Good"),
            Mark.Warn => ("\uE8C9", "Bg", "Warn"),
            Mark.Bad => ("\uE711", "Text", "Danger"),
            Mark.Waiting => ("\uE916", "AccentText", "AccentSoft"),
            _ => ("\uE712", "Faint", "Field"),
        };
        glyph.Foreground = (Brush)FindResource(fg);
        mark.Background = (Brush)FindResource(bg);
    }

    private void Recheck_Click(object sender, RoutedEventArgs e) => RunChecks();

    private async void Firewall_Click(object sender, RoutedEventArgs e)
    {
        if (_host.UxPlayPath is not { } exe) return;
        FirewallButton.IsEnabled = false;
        var ok = await Task.Run(() => FirewallHelper.AddRule(exe));
        FirewallButton.IsEnabled = true;
        if (ok) RunChecks();
    }

    private async void Network_Click(object sender, RoutedEventArgs e)
    {
        if (NetworkButton.Content as string == "Open settings")
        {
            OpenUrl("ms-settings:network-status");
            return;
        }
        NetworkButton.IsEnabled = false;
        var ok = await Task.Run(SystemChecks.MakeConnectedNetworksPrivate);
        NetworkButton.IsEnabled = true;
        if (ok) RunChecks();
    }

    // ================= 3. Connect =================

    private void OnReceiverChanged()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(OnReceiverChanged);
            return;
        }
        if (_page == 2 && !_frozen) UpdateLive();
    }

    private enum Live { Missing, Stopped, Starting, Waiting, Asking, Allowed, Connected }

    private void UpdateLive()
    {
        var status = _host.Status;
        var pending = _host.PendingDevice;
        var live = (status.State, pending) switch
        {
            _ when _host.UxPlayPath == null && !_host.IsRunning => Live.Missing,
            (ReceiverState.Connected or ReceiverState.Mirroring, _) => Live.Connected,
            (_, not null) => Live.Asking,
            _ when _allowed != null && status.State == ReceiverState.Waiting => Live.Allowed,
            (ReceiverState.Waiting, _) => Live.Waiting,
            (ReceiverState.Starting, _) => Live.Starting,
            _ => Live.Stopped,
        };
        var device = DeviceModels.Describe(status.ClientName, status.ClientModel);
        ShowLive(live, pending?.Name is { Length: > 0 } n ? n : pending != null ? "A device" : _allowed?.Name ?? "", device);
    }

    private Live _live;

    private void ShowLive(Live live, string asking, string connected)
    {
        _live = live;
        var name = ConnectName.Text;
        var (mark, title, text, primary, secondary) = live switch
        {
            Live.Missing => (Mark.Bad, "The receiver is missing",
                "uxplay.exe isn't next to PadCast. Download the full PadCast release from GitHub.", "Download", (string?)null),
            Live.Stopped => (Mark.Warn, "The receiver isn't running", $"Start it, then choose {name} on your iPad.",
                "Start", null),
            Live.Starting => (Mark.Busy, "Starting the receiver…", "This takes a second.", null, null),
            Live.Waiting => (Mark.Waiting, "Waiting for your iPad", $"{name} is ready. Follow the steps above.", null, null),
            Live.Asking => (Mark.Warn, $"{asking} wants to connect",
                "Allow it if it's yours. Anyone on your network can try to connect.", "Allow", "Block"),
            Live.Allowed => (Mark.Good, $"{asking} is allowed", $"Choose {name} in Screen Mirroring on it once more.",
                null, null),
            _ => (Mark.Good, $"{(connected.Length > 0 ? connected : "Your iPad")} is connected",
                "It works. Click Next for a few tips.", null, null),
        };
        SetMark(LiveMark, LiveGlyph, mark);
        // While the iPad isn't connected yet, the card's own button is the thing to press, not Next.
        EmphasizeNext(live == Live.Connected);
        Pulse(live == Live.Waiting);
        LiveTitle.Text = title;
        LiveText.Text = text;
        LivePrimary.Content = primary;
        LivePrimary.Visibility = primary != null ? Visibility.Visible : Visibility.Collapsed;
        LiveSecondary.Content = secondary;
        LiveSecondary.Visibility = secondary != null ? Visibility.Visible : Visibility.Collapsed;
        LiveButtons.Visibility = primary != null ? Visibility.Visible : Visibility.Collapsed;
        LiveCard.BorderBrush = (Brush)FindResource(live == Live.Connected ? "Good" : live == Live.Asking ? "Warn" : "Line");
        ConnectHelp.Visibility = live is Live.Waiting or Live.Allowed ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>A slow breathing of the waiting mark, so it reads as "listening", not stuck.</summary>
    private void Pulse(bool on)
    {
        if (!on || !SystemParameters.ClientAreaAnimation)
        {
            LiveMark.BeginAnimation(OpacityProperty, null);
            return;
        }
        LiveMark.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0.35, TimeSpan.FromSeconds(1.1))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
        });
    }

    private void LivePrimary_Click(object sender, RoutedEventArgs e)
    {
        switch (_live)
        {
            case Live.Missing:
                OpenUrl(AppUpdate.ReleasesPage);
                break;
            case Live.Stopped:
                _host.StartReceiver();
                UpdateLive();
                break;
            case Live.Asking:
                _allowed = _host.PendingDevice;
                _host.AllowPendingDevice();
                UpdateLive();
                break;
        }
    }

    private void LiveSecondary_Click(object sender, RoutedEventArgs e)
    {
        if (_live != Live.Asking) return;
        _host.BlockPendingDevice();
        UpdateLive();
    }

    private static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception) { /* nothing to open it with */ }
    }

    // ================= Screenshots =================

    /// <summary>For CI screenshots: shows one step with made-up results.</summary>
    public void Demo(string step)
    {
        _frozen = true;
        switch (step)
        {
            case "checks":
                ShowPage(1);
                ShowChecks(FirewallState(CheckResult.Problem, "uxplay.exe"),
                    NetworkState(new[] { new ConnectedNetwork("FRITZ!Box 7590", NetworkCategory.Public) }),
                    LinkState(NetworkAdvice.Assess(new LinkInfo(LinkKind.WiFi, 1201, 5.5, 88), QualityPreset.High)));
                break;
            case "checks-ok":
                ShowPage(1);
                ShowChecks(FirewallState(CheckResult.Ok, "uxplay.exe"),
                    NetworkState(new[] { new ConnectedNetwork("FRITZ!Box 7590", NetworkCategory.Private) }),
                    LinkState(NetworkAdvice.Assess(new LinkInfo(LinkKind.WiFi, 286, 2.437, 62), QualityPreset.High)));
                break;
            case "connect":
            case "connect-ask":
            case "connect-done":
                ShowPage(2);
                ConnectName.Text = _host.ShownName(_host.DeviceName);
                if (step == "connect") ShowLive(Live.Waiting, "", "");
                else if (step == "connect-ask") ShowLive(Live.Asking, "Lena's iPad", "");
                else ShowLive(Live.Connected, "", "Max's iPad");
                break;
            case "done":
                ShowPage(3);
                break;
            default:
                ShowPage(0);
                break;
        }
    }
}
