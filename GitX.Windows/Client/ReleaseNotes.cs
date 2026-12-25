using System.Text.RegularExpressions;

namespace GitX.Client;

public enum ReleaseNoteBlockKind
{
    Heading,
    Paragraph,
    ListItem,
    Quote,
    CodeBlock,
    Divider
}

public sealed record ReleaseNoteSpan(string Text, bool Bold = false, bool Italic = false, bool Code = false, string? LinkUrl = null);

public sealed record ReleaseNoteBlock(ReleaseNoteBlockKind Kind, int Level, string Marker, ReleaseNoteSpan[] Spans, string RawText = "");

public static partial class ReleaseNotes
{
    [GeneratedRegex(@"^(#{1,6})\s+(.+?)\s*#*$")]
    private static partial Regex HeadingRegex();

    [GeneratedRegex(@"^(\s*)([-*+])\s+(.*)$")]
    private static partial Regex UnorderedListRegex();

    [GeneratedRegex(@"^(\s*)(\d+)\.\s+(.*)$")]
    private static partial Regex OrderedListRegex();

    [GeneratedRegex(@"^([-*_])(?:\s*\1){2,}\s*$")]
    private static partial Regex DividerRegex();

    public static ReleaseNoteBlock[] Parse(string? markdown, string? version = null)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return [];
        var lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n');

        var blocks = new List<ReleaseNoteBlock>();
        int i = 0;
        while (i < lines.Length)
        {
            var raw = lines[i];
            var trimmed = raw.Trim();

            if (trimmed.Length == 0)
            {
                i++;
                continue;
            }

            // Fenced code block
            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                var codeLines = new List<string>();
                i++;
                while (i < lines.Length && !lines[i].Trim().StartsWith("```", StringComparison.Ordinal))
                {
                    codeLines.Add(lines[i]);
                    i++;
                }
                if (i < lines.Length) i++; // skip closing fence
                var codeText = string.Join("\n", codeLines);
                blocks.Add(new ReleaseNoteBlock(ReleaseNoteBlockKind.CodeBlock, 0, "", [new ReleaseNoteSpan(codeText, Code: true)], codeText));
                continue;
            }

            // Divider
            if (DividerRegex().IsMatch(trimmed))
            {
                blocks.Add(new ReleaseNoteBlock(ReleaseNoteBlockKind.Divider, 0, "", []));
                i++;
                continue;
            }

            // Heading
            var hm = HeadingRegex().Match(trimmed);
            if (hm.Success)
            {
                var level = hm.Groups[1].Value.Length;
                var text = hm.Groups[2].Value.Trim();
                blocks.Add(new ReleaseNoteBlock(ReleaseNoteBlockKind.Heading, level, "", ParseInline(text), text));
                i++;
                continue;
            }

            // Blockquote
            if (trimmed.StartsWith('>'))
            {
                var quoteLines = new List<string>();
                while (i < lines.Length && lines[i].TrimStart().StartsWith('>'))
                {
                    var q = lines[i].TrimStart();
                    q = q[1..];
                    if (q.StartsWith(' ')) q = q[1..];
                    quoteLines.Add(q);
                    i++;
                }
                var joined = string.Join("\n", quoteLines).Trim();
                blocks.Add(new ReleaseNoteBlock(ReleaseNoteBlockKind.Quote, 0, "", ParseInline(joined), joined));
                continue;
            }

            // Unordered list item
            var ul = UnorderedListRegex().Match(raw);
            if (ul.Success)
            {
                var depth = ul.Groups[1].Value.Length / 2;
                var itemText = ul.Groups[3].Value.Trim();
                blocks.Add(new ReleaseNoteBlock(ReleaseNoteBlockKind.ListItem, depth, "•", ParseInline(itemText), itemText));
                i++;
                continue;
            }

            // Ordered list item
            var ol = OrderedListRegex().Match(raw);
            if (ol.Success)
            {
                var depth = ol.Groups[1].Value.Length / 2;
                var marker = ol.Groups[2].Value + ".";
                var itemText = ol.Groups[3].Value.Trim();
                blocks.Add(new ReleaseNoteBlock(ReleaseNoteBlockKind.ListItem, depth, marker, ParseInline(itemText), itemText));
                i++;
                continue;
            }

            // Paragraph (merge consecutive plain text lines)
            var paraLines = new List<string> { trimmed };
            i++;
            while (i < lines.Length)
            {
                var nextRaw = lines[i];
                var nextTrim = nextRaw.Trim();
                if (nextTrim.Length == 0
                    || nextTrim.StartsWith("```", StringComparison.Ordinal)
                    || nextTrim.StartsWith('>')
                    || DividerRegex().IsMatch(nextTrim)
                    || HeadingRegex().IsMatch(nextTrim)
                    || UnorderedListRegex().IsMatch(nextRaw)
                    || OrderedListRegex().IsMatch(nextRaw))
                {
                    break;
                }
                paraLines.Add(nextTrim);
                i++;
            }
            var paraText = string.Join("\n", paraLines);
            blocks.Add(new ReleaseNoteBlock(ReleaseNoteBlockKind.Paragraph, 0, "", ParseInline(paraText), paraText));
        }

        // Deduplicate leading heading matching the update dialog title (e.g., "## GitX v0.2.0").
        if (blocks.Count > 1 && !string.IsNullOrWhiteSpace(version)
            && blocks[0].Kind == ReleaseNoteBlockKind.Heading && blocks[0].Level <= 2)
        {
            var ver = version.Trim().TrimStart('v', 'V');
            var headingPlain = string.Concat(blocks[0].Spans.Select(s => s.Text)).Trim();
            if (string.Equals(headingPlain, $"GitX v{ver}", StringComparison.OrdinalIgnoreCase)
                || string.Equals(headingPlain, $"v{ver}", StringComparison.OrdinalIgnoreCase))
            {
                blocks.RemoveAt(0);
            }
        }

        return [.. blocks];
    }

    public static ReleaseNoteSpan[] ParseInline(string text)
    {
        if (string.IsNullOrEmpty(text)) return [];
        var spans = new List<ReleaseNoteSpan>();
        var buffer = new System.Text.StringBuilder();

        void Flush()
        {
            if (buffer.Length > 0)
            {
                spans.Add(new ReleaseNoteSpan(buffer.ToString()));
                buffer.Clear();
            }
        }

        int i = 0;
        while (i < text.Length)
        {
            // Inline code `...`
            if (text[i] == '`')
            {
                int close = text.IndexOf('`', i + 1);
                if (close > i + 1)
                {
                    Flush();
                    spans.Add(new ReleaseNoteSpan(text[(i + 1)..close], Code: true));
                    i = close + 1;
                    continue;
                }
                buffer.Append(text[i++]);
                continue;
            }

            // Markdown link [label](url)
            if (text[i] == '[')
            {
                int closeBracket = text.IndexOf(']', i + 1);
                if (closeBracket > i + 1 && closeBracket + 1 < text.Length && text[closeBracket + 1] == '(')
                {
                    int closeParen = text.IndexOf(')', closeBracket + 2);
                    if (closeParen > closeBracket + 2)
                    {
                        var label = text[(i + 1)..closeBracket];
                        var url = text[(closeBracket + 2)..closeParen].Trim();
                        Flush();
                        var safeUrl = IsSafeHttpUrl(url) ? url : null;
                        spans.Add(new ReleaseNoteSpan(label, LinkUrl: safeUrl));
                        i = closeParen + 1;
                        continue;
                    }
                }
                buffer.Append(text[i++]);
                continue;
            }

            // Bold **...** or __...__
            if (i + 1 < text.Length && ((text[i] == '*' && text[i + 1] == '*') || (text[i] == '_' && text[i + 1] == '_')))
            {
                string marker = text.Substring(i, 2);
                int close = text.IndexOf(marker, i + 2, StringComparison.Ordinal);
                if (close > i + 2)
                {
                    Flush();
                    var inner = text[(i + 2)..close];
                    foreach (var s in ParseInline(inner))
                        spans.Add(s with { Bold = true });
                    i = close + 2;
                    continue;
                }
                buffer.Append(text[i++]);
                continue;
            }

            // Italic *...* (single asterisk, not followed by whitespace)
            if (text[i] == '*' && i + 1 < text.Length && !char.IsWhiteSpace(text[i + 1]))
            {
                int close = text.IndexOf('*', i + 1);
                if (close > i + 1 && !char.IsWhiteSpace(text[close - 1]))
                {
                    Flush();
                    var inner = text[(i + 1)..close];
                    foreach (var s in ParseInline(inner))
                        spans.Add(s with { Italic = true });
                    i = close + 1;
                    continue;
                }
                buffer.Append(text[i++]);
                continue;
            }

            buffer.Append(text[i++]);
        }

        Flush();
        return [.. spans];
    }

    private static bool IsSafeHttpUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && (uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)
            || uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase));
}
