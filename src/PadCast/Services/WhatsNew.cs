using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PadCast.Core;

namespace PadCast.Services;

/// <summary>
/// The "What's new" notes: whats-new/&lt;version&gt;.md (plus images) from the repository, embedded in
/// the app at build time, rendered into a FlowDocument.
/// </summary>
public static class WhatsNew
{
    private static readonly Assembly Asm = typeof(WhatsNew).Assembly;

    private static string? FindResource(string relativePath)
    {
        var wanted = "whats-new/" + relativePath.Replace('\\', '/').TrimStart('.', '/');
        return Asm.GetManifestResourceNames()
            .FirstOrDefault(n => string.Equals(n.Replace('\\', '/'), wanted, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The notes for a version (e.g. "0.3.0"), or null when there are none.</summary>
    public static string? Load(string version)
    {
        var name = FindResource(version + ".md");
        if (name == null) return null;
        using var stream = Asm.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>The newest notes in the app (for "What's new" in a build that has none of its own).</summary>
    public static (string Version, string Markdown)? LoadLatest()
    {
        var latest = Asm.GetManifestResourceNames()
            .Select(n => n.Replace('\\', '/'))
            .Where(n => n.StartsWith("whats-new/") && n.EndsWith(".md") && n.Count(c => c == '/') == 1)
            .Select(n => n["whats-new/".Length..^3])
            .Select(v => (Text: v, Version: AppUpdate.ParseVersion(v)))
            .Where(x => x.Version != null)
            .OrderByDescending(x => x.Version)
            .FirstOrDefault();
        return latest.Text == null ? null : (latest.Text, Load(latest.Text)!);
    }

    public static FlowDocument Render(string markdown, Func<string, Brush> brush)
    {
        var doc = new FlowDocument
        {
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
            FontSize = 13.5,
            Foreground = brush("Text"),
            PagePadding = new Thickness(0),
            TextAlignment = TextAlignment.Left,
        };
        List? list = null;
        foreach (var block in Markdown.Parse(markdown))
        {
            if (block is MdListItem item)
            {
                var marker = item.Numbered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc;
                if (list == null || list.MarkerStyle != marker)
                {
                    list = new List { MarkerStyle = marker, Margin = new Thickness(0, 0, 0, 10), Padding = new Thickness(22, 0, 0, 0) };
                    if (item.Numbered) list.StartIndex = item.Number;
                    doc.Blocks.Add(list);
                }
                var p = Inlines(new Paragraph { Margin = new Thickness(0, 0, 0, 4) }, item.Inlines, brush);
                list.ListItems.Add(new ListItem(p));
                continue;
            }
            list = null;
            switch (block)
            {
                case MdHeading h:
                    doc.Blocks.Add(Inlines(new Paragraph
                    {
                        FontSize = h.Level switch { 1 => 22, 2 => 17, _ => 14.5 },
                        FontWeight = FontWeights.SemiBold,
                        Margin = new Thickness(0, doc.Blocks.Count == 0 ? 0 : 14, 0, 6),
                    }, h.Inlines, brush));
                    break;
                case MdParagraph p:
                    doc.Blocks.Add(Inlines(new Paragraph { Margin = new Thickness(0, 0, 0, 10), LineHeight = 20 }, p.Inlines, brush));
                    break;
                case MdQuote q:
                    var quote = Inlines(new Paragraph { Margin = new Thickness(0) }, q.Inlines, brush);
                    doc.Blocks.Add(new Section(quote)
                    {
                        BorderBrush = brush("Accent"),
                        BorderThickness = new Thickness(3, 0, 0, 0),
                        Background = brush("AccentSoft"),
                        Padding = new Thickness(12, 8, 12, 8),
                        Margin = new Thickness(0, 0, 0, 10),
                    });
                    break;
                case MdRule:
                    doc.Blocks.Add(new BlockUIContainer(new Border
                    {
                        Height = 1, Background = brush("Line"), Margin = new Thickness(0, 6, 0, 12),
                    }));
                    break;
                case MdImage img when LoadImage(img.Source) is { } source:
                    var image = new Image { Source = source, Stretch = Stretch.Uniform, MaxHeight = 420, ToolTip = img.Alt };
                    RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
                    var border = new Border
                    {
                        CornerRadius = new CornerRadius(10), BorderBrush = brush("Line"), BorderThickness = new Thickness(1),
                        Child = image, ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Left,
                    };
                    var stack = new StackPanel { Margin = new Thickness(0, 2, 0, 12) };
                    stack.Children.Add(border);
                    if (img.Alt.Length > 0)
                        stack.Children.Add(new TextBlock
                        {
                            Text = img.Alt, Foreground = brush("Muted"), FontSize = 12, Margin = new Thickness(2, 6, 0, 0),
                            TextWrapping = TextWrapping.Wrap,
                        });
                    doc.Blocks.Add(new BlockUIContainer(stack));
                    break;
            }
        }
        return doc;
    }

    private static Paragraph Inlines(Paragraph p, IEnumerable<MdInline> inlines, Func<string, Brush> brush)
    {
        foreach (var i in inlines)
        {
            Inline run = i.Style switch
            {
                MdStyle.Bold => new Bold(new Run(i.Text)),
                MdStyle.Italic => new Italic(new Run(i.Text)),
                MdStyle.Code => new Run(i.Text)
                {
                    FontFamily = new FontFamily("Cascadia Mono, Consolas"), Background = brush("Field"), FontSize = 12.5,
                },
                _ => new Run(i.Text),
            };
            if (i.Link != null && Uri.TryCreate(i.Link, UriKind.Absolute, out var uri) &&
                (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
            {
                var link = new Hyperlink(run) { NavigateUri = uri, Foreground = brush("AccentText"), ToolTip = uri.ToString() };
                link.RequestNavigate += (_, e) => OpenUrl(e.Uri.ToString());
                run = link;
            }
            p.Inlines.Add(run);
        }
        return p;
    }

    private static BitmapSource? LoadImage(string source)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            if (Uri.TryCreate(source, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
            {
                bmp.UriSource = uri;
            }
            else
            {
                var name = FindResource(source);
                if (name == null) return null;
                bmp.StreamSource = Asm.GetManifestResourceStream(name);
            }
            bmp.EndInit();
            return bmp;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception) { /* no browser */ }
    }
}
