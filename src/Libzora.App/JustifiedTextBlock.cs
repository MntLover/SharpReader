using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace Libzora;

/// <summary>
/// A <see cref="TextBlock"/> that justifies soft-wrapped CJK, English, and mixed
/// lines cleanly to the right edge, because Avalonia's built-in justification only
/// expands ASCII word spaces and leaves pure CJK lines ragged.
/// </summary>
public sealed class JustifiedTextBlock : TextBlock
{
    private CachedLayoutKey? _cacheKey;
    private RenderedLine[] _cachedLines = [];

    static JustifiedTextBlock()
    {
        TextWrappingProperty.OverrideDefaultValue<JustifiedTextBlock>(TextWrapping.Wrap);
        HorizontalAlignmentProperty.OverrideDefaultValue<JustifiedTextBlock>(
            Avalonia.Layout.HorizontalAlignment.Stretch);
    }

    protected override void RenderTextLayout(DrawingContext context, Point origin)
    {
        if (Inlines is { Count: > 0 }
            || TextWrapping == TextWrapping.NoWrap
            || TextLayout is not { TextLines.Count: > 0 } layout
            || string.IsNullOrEmpty(Text))
        {
            base.RenderTextLayout(context, origin);
            return;
        }

        var targetWidth = Bounds.Width > 0
            ? Bounds.Width
            : double.IsFinite(layout.MaxWidth) && layout.MaxWidth > 0
                ? layout.MaxWidth
                : 0d;
        if (targetWidth <= 1)
        {
            base.RenderTextLayout(context, origin);
            return;
        }

        var foreground = Foreground ?? Brushes.Black;
        var typeface = new Typeface(FontFamily, FontStyle, FontWeight, FontStretch);
        var key = new CachedLayoutKey(
            Text,
            Math.Round(targetWidth, 2),
            FontSize,
            LineHeight,
            MaxLines,
            TextTrimming,
            typeface,
            foreground);
        if (!Equals(_cacheKey, key))
        {
            _cachedLines = BuildRenderedLines(Text, layout, targetWidth, typeface, FontSize, LineHeight, foreground);
            _cacheKey = key;
        }

        var y = 0d;
        for (var i = 0; i < _cachedLines.Length; i++)
        {
            var entry = _cachedLines[i];
            if (entry.Tokens is { Length: > 0 } tokens)
            {
                for (var t = 0; t < tokens.Length; t++)
                {
                    var item = tokens[t];
                    item.Layout.Draw(context, origin + new Vector(item.X, y + item.YOffset));
                }
            }
            else
            {
                entry.SourceLine.Draw(context, origin + new Vector(0, y));
            }
            y += entry.SourceLine.Height;
        }
    }

    private static RenderedLine[] BuildRenderedLines(
        string text,
        TextLayout layout,
        double targetWidth,
        Typeface typeface,
        double fontSize,
        double lineHeight,
        IBrush foreground)
    {
        var lines = layout.TextLines;
        var result = new RenderedLine[lines.Count];
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var isSoftWrappedLine = i < lines.Count - 1
                && line.NewLineLength == 0
                && !line.HasCollapsed;
            var contentLength = line.Length - line.NewLineLength - line.TrailingWhitespaceLength;
            var lineStart = line.FirstTextSourceIndex;
            if (!isSoftWrappedLine
                || contentLength <= 1
                || line.Width < targetWidth * 0.65
                || lineStart < 0
                || lineStart + contentLength > text.Length)
            {
                result[i] = new RenderedLine(line, null);
                continue;
            }

            var slice = text.AsSpan(lineStart, contentLength).TrimEnd();
            if (slice.Length <= 1)
            {
                result[i] = new RenderedLine(line, null);
                continue;
            }

            var positioned = TryBuildJustifiedTokens(slice, line, targetWidth, typeface, fontSize, lineHeight, foreground);
            result[i] = new RenderedLine(line, positioned);
        }

        return result;
    }

    private static PositionedToken[]? TryBuildJustifiedTokens(
        ReadOnlySpan<char> slice,
        TextLine sourceLine,
        double targetWidth,
        Typeface typeface,
        double fontSize,
        double lineHeight,
        IBrush foreground)
    {
        var rawTokens = Tokenize(slice, out var hasCjk);
        if (rawTokens.Count < 2)
        {
            return null;
        }

        var tokenLayouts = new TextLayout[rawTokens.Count];
        var gapWeights = new double[rawTokens.Count - 1];
        var totalContentWidth = 0d;
        var totalWeight = 0d;

        for (var i = 0; i < rawTokens.Count; i++)
        {
            var token = rawTokens[i];
            var tokenLayout = new TextLayout(
                token.Text,
                typeface,
                fontSize,
                foreground,
                TextAlignment.Left,
                TextWrapping.NoWrap,
                lineHeight: lineHeight);
            tokenLayouts[i] = tokenLayout;
            if (!token.IsSpace)
            {
                totalContentWidth += tokenLayout.Width;
            }
            else
            {
                // Preserve base space width, then distribute any leftover slack
                // across eligible gaps below.
                totalContentWidth += tokenLayout.WidthIncludingTrailingWhitespace;
            }
        }

        var extra = targetWidth - totalContentWidth;
        if (extra <= 0.5)
        {
            return null;
        }

        for (var i = 0; i < rawTokens.Count - 1; i++)
        {
            var current = rawTokens[i];
            var next = rawTokens[i + 1];
            double weight;
            if (!hasCjk)
            {
                // Pure Latin prose only expands word spaces, never inside words.
                weight = current.IsSpace || next.IsSpace ? 0.5 : 0d;
            }
            else if (current.IsSpace || next.IsSpace)
            {
                weight = 0.5;
            }
            else
            {
                weight = 1.0;
            }

            gapWeights[i] = weight;
            totalWeight += weight;
        }

        if (totalWeight <= 0)
        {
            return null;
        }

        var positioned = new List<PositionedToken>(rawTokens.Count);
        var x = 0d;
        for (var i = 0; i < rawTokens.Count; i++)
        {
            var token = rawTokens[i];
            var tokenLayout = tokenLayouts[i];
            if (!token.IsSpace)
            {
                var tokenBaseline = tokenLayout.TextLines.Count > 0 ? tokenLayout.TextLines[0].Baseline : sourceLine.Baseline;
                positioned.Add(new PositionedToken(tokenLayout, x, sourceLine.Baseline - tokenBaseline));
                x += tokenLayout.Width;
            }
            else
            {
                x += tokenLayout.WidthIncludingTrailingWhitespace;
            }

            if (i < gapWeights.Length && gapWeights[i] > 0)
            {
                x += extra * (gapWeights[i] / totalWeight);
            }
        }

        return positioned.ToArray();
    }

    private static List<LineToken> Tokenize(ReadOnlySpan<char> slice, out bool hasCjk)
    {
        var tokens = new List<LineToken>();
        hasCjk = false;
        var index = 0;
        var sb = new StringBuilder();

        while (index < slice.Length)
        {
            var ch = slice[index];
            if (char.IsWhiteSpace(ch))
            {
                var start = index;
                while (index < slice.Length && char.IsWhiteSpace(slice[index]))
                {
                    index++;
                }
                tokens.Add(new LineToken(slice[start..index].ToString(), IsSpace: true));
                continue;
            }

            if (IsAsciiWordChar(ch))
            {
                sb.Clear();
                while (index < slice.Length && (IsAsciiWordChar(slice[index]) || IsInternalConnector(slice, index)))
                {
                    sb.Append(slice[index++]);
                }
                tokens.Add(new LineToken(sb.ToString(), IsSpace: false));
                continue;
            }

            Rune.DecodeFromUtf16(slice[index..], out var rune, out var utf16Len);
            if (IsCjkOrFullwidth(rune.Value))
            {
                hasCjk = true;
            }

            // Keep combining marks attached to their base character.
            var end = index + Math.Max(1, utf16Len);
            while (end < slice.Length && CharUnicodeInfo.GetUnicodeCategory(slice[end]) == UnicodeCategory.NonSpacingMark)
            {
                end++;
            }
            tokens.Add(new LineToken(slice[index..end].ToString(), IsSpace: false));
            index = end;
        }

        return tokens;
    }

    private static bool IsAsciiWordChar(char ch) =>
        ch is (>= '0' and <= '9') or (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or '_';

    private static bool IsInternalConnector(ReadOnlySpan<char> slice, int index)
    {
        var ch = slice[index];
        return ch is '-' or '\'' or '’' or '.' or '/'
            && index + 1 < slice.Length
            && IsAsciiWordChar(slice[index + 1]);
    }

    private static bool IsCjkOrFullwidth(int scalar) =>
        scalar is (>= 0x2E80 and <= 0x9FFF)
            or (>= 0xF900 and <= 0xFAFF)
            or (>= 0xFE30 and <= 0xFE4F)
            or (>= 0x3000 and <= 0x303F)
            or (>= 0x3040 and <= 0x30FF)
            or (>= 0xAC00 and <= 0xD7AF)
            or (>= 0xFF00 and <= 0xFFEF)
            or (>= 0x20000 and <= 0x2FA1F);

    private readonly record struct LineToken(string Text, bool IsSpace);
    private readonly record struct PositionedToken(TextLayout Layout, double X, double YOffset);
    private readonly record struct RenderedLine(TextLine SourceLine, PositionedToken[]? Tokens);
    private readonly record struct CachedLayoutKey(
        string Text,
        double Width,
        double FontSize,
        double LineHeight,
        int MaxLines,
        TextTrimming TextTrimming,
        Typeface Typeface,
        IBrush Foreground);
}
