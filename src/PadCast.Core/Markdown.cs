using System.Text;
using System.Text.RegularExpressions;

namespace PadCast.Core;

// A deliberately small Markdown reader for the "What's new" notes. Supported:
//   # / ## / ### headings, paragraphs, "- " / "* " bullets, "1. " numbered items, "> " quotes,
//   --- rules, images on their own line ![alt](path), <!-- comments -->,
//   and inline **bold**, *italic* / _italic_, `code`, [links](https://…).

public abstract record MdBlock;
public sealed record MdHeading(int Level, IReadOnlyList<MdInline> Inlines) : MdBlock;
public sealed record MdParagraph(IReadOnlyList<MdInline> Inlines) : MdBlock;
public sealed record MdListItem(bool Numbered, int Number, IReadOnlyList<MdInline> Inlines) : MdBlock;
public sealed record MdQuote(IReadOnlyList<MdInline> Inlines) : MdBlock;
public sealed record MdImage(string Source, string Alt) : MdBlock;
public sealed record MdRule : MdBlock;

public enum MdStyle { Plain, Bold, Italic, Code }
public sealed record MdInline(string Text, MdStyle Style = MdStyle.Plain, string? Link = null);

public static class Markdown
{
    private static readonly Regex ImageLine = new(@"^!\[(?<alt>[^\]]*)\]\((?<src>[^)\s]+)(\s+""[^""]*"")?\)$");
    private static readonly Regex Numbered = new(@"^(?<n>\d{1,3})[.)]\s+(?<t>.*)$");
    private static readonly Regex Inline = new(
        @"\*\*(?<b>.+?)\*\*|`(?<c>[^`]+)`|\[(?<lt>[^\]]+)\]\((?<lu>[^)\s]+)\)|(?<![\w*])\*(?<i>[^*\s][^*]*?)\*(?![\w*])|(?<!\w)_(?<i2>[^_\s][^_]*?)_(?!\w)");

    public static List<MdBlock> Parse(string? text)
    {
        var blocks = new List<MdBlock>();
        var paragraph = new StringBuilder();

        void FlushParagraph()
        {
            if (paragraph.Length == 0) return;
            blocks.Add(new MdParagraph(ParseInlines(paragraph.ToString())));
            paragraph.Clear();
        }

        var source = Regex.Replace(text ?? "", "<!--.*?-->", "", RegexOptions.Singleline);
        foreach (var raw in source.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0)
            {
                FlushParagraph();
                continue;
            }

            if (line.StartsWith('#'))
            {
                var level = line.TakeWhile(c => c == '#').Count();
                if (level <= 6 && line.Length > level && line[level] == ' ')
                {
                    FlushParagraph();
                    blocks.Add(new MdHeading(level, ParseInlines(line[(level + 1)..].Trim())));
                    continue;
                }
            }
            if (line is "---" or "***" or "___")
            {
                FlushParagraph();
                blocks.Add(new MdRule());
                continue;
            }
            if (ImageLine.Match(line) is { Success: true } img)
            {
                FlushParagraph();
                blocks.Add(new MdImage(img.Groups["src"].Value, img.Groups["alt"].Value));
                continue;
            }
            if (line.StartsWith("- ") || line.StartsWith("* ") || line.StartsWith("+ "))
            {
                FlushParagraph();
                blocks.Add(new MdListItem(false, 0, ParseInlines(line[2..].Trim())));
                continue;
            }
            if (Numbered.Match(line) is { Success: true } num)
            {
                FlushParagraph();
                blocks.Add(new MdListItem(true, int.Parse(num.Groups["n"].Value), ParseInlines(num.Groups["t"].Value)));
                continue;
            }
            if (line.StartsWith('>'))
            {
                FlushParagraph();
                blocks.Add(new MdQuote(ParseInlines(line.TrimStart('>').Trim())));
                continue;
            }

            if (paragraph.Length > 0) paragraph.Append(' ');
            paragraph.Append(line);
        }
        FlushParagraph();
        return blocks;
    }

    public static List<MdInline> ParseInlines(string text)
    {
        var result = new List<MdInline>();
        var pos = 0;
        foreach (Match m in Inline.Matches(text))
        {
            if (m.Index > pos) result.Add(new MdInline(text[pos..m.Index]));
            if (m.Groups["b"].Success) result.Add(new MdInline(m.Groups["b"].Value, MdStyle.Bold));
            else if (m.Groups["c"].Success) result.Add(new MdInline(m.Groups["c"].Value, MdStyle.Code));
            else if (m.Groups["lt"].Success) result.Add(new MdInline(m.Groups["lt"].Value, MdStyle.Plain, m.Groups["lu"].Value));
            else if (m.Groups["i"].Success) result.Add(new MdInline(m.Groups["i"].Value, MdStyle.Italic));
            else result.Add(new MdInline(m.Groups["i2"].Value, MdStyle.Italic));
            pos = m.Index + m.Length;
        }
        if (pos < text.Length) result.Add(new MdInline(text[pos..]));
        return result;
    }
}
