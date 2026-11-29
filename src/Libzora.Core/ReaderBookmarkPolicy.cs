namespace Libzora.Core;

/// <summary>
/// Matches the visible reader position to a saved bookmark. A fragment is
/// useful for navigation, but it is not sufficient for the corner indicator:
/// many EPUB chapters keep the same document fragment while the reader moves
/// through multiple pages.
/// </summary>
public static class ReaderBookmarkPolicy
{
    public const int DefaultQuoteLength = 100;

    /// <summary>
    /// Extracts the first meaningful visible paragraph for a bookmark quote,
    /// keeping the raw text exact (without synthetic ellipsis) so legacy
    /// substring fallback lookup continues to match <c>BodyText</c>.
    /// </summary>
    public static string? ExtractPageQuote(string? visiblePageText, int maxLength = DefaultQuoteLength)
    {
        if (string.IsNullOrWhiteSpace(visiblePageText) || maxLength <= 0)
            return null;

        var candidate = SelectPrimaryParagraph(visiblePageText);
        if (string.IsNullOrEmpty(candidate))
            return null;

        if (candidate.Length <= maxLength)
            return candidate;

        var cutoff = FindNaturalCutoff(candidate, maxLength, out _);
        return candidate[..Math.Max(1, cutoff)].TrimEnd();
    }

    /// <summary>
    /// Formats a stored bookmark quote for card display, normalizing old
    /// multi-paragraph captures to the first meaningful paragraph without
    /// quotation marks or mid-word trailing blanks.
    /// </summary>
    public static string FormatDisplayQuote(string? storedQuote, int maxLength = DefaultQuoteLength)
    {
        if (string.IsNullOrWhiteSpace(storedQuote) || maxLength <= 0)
            return string.Empty;

        var candidate = SelectPrimaryParagraph(storedQuote);
        if (string.IsNullOrEmpty(candidate))
            return string.Empty;

        if (candidate.Length <= maxLength)
            return candidate;

        var cutoff = FindNaturalCutoff(candidate, maxLength, out var endedOnSentence);
        var slice = candidate[..Math.Max(1, cutoff)].TrimEnd();
        if (endedOnSentence || slice.EndsWith('…'))
            return slice;

        slice = slice.TrimEnd(' ', '\t', ',', '，', '、', ';', '；', ':', '：', '-', '—', '·');
        return slice.Length == 0 ? candidate[..Math.Max(1, cutoff)] + "…" : slice + "…";
    }

    private static string SelectPrimaryParagraph(string text)
    {
        var paragraphs = new List<string>(2);
        foreach (var rawLine in text.ReplaceLineEndings("\n").Split('\n'))
        {
            var normalized = string.Join(
                " ",
                rawLine.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (normalized.Length == 0) continue;
            paragraphs.Add(normalized);
            if (paragraphs.Count >= 2 && paragraphs[0].Length >= 12)
                break;
        }

        if (paragraphs.Count == 0)
            return string.Empty;

        // If a page opens with only a short tail fragment from the previous
        // paragraph before a break, prefer the opening of the full paragraph below.
        return paragraphs.Count > 1 && paragraphs[0].Length < 12
            ? paragraphs[1]
            : paragraphs[0];
    }

    private static int FindNaturalCutoff(string text, int maxLength, out bool endedOnSentence)
    {
        endedOnSentence = false;
        var limit = Math.Min(maxLength, text.Length);
        if (limit > 0 && char.IsHighSurrogate(text[limit - 1]))
            limit--;
        var minSearch = Math.Max(12, limit / 2);

        for (var i = limit - 1; i >= minSearch; i--)
        {
            var ch = text[i];
            if (ch is '。' or '！' or '？' or '!' or '?'
                || (ch == '.' && !IsDecimalPoint(text, i)))
            {
                var end = i + 1;
                if (end < text.Length && end < maxLength && text[end] is '”' or '’' or '」' or '』' or '"' or ')')
                    end++;
                endedOnSentence = true;
                return end;
            }
        }

        for (var i = limit - 1; i >= minSearch; i--)
        {
            var ch = text[i];
            if (ch is '；' or '：' or '，' or '、' or ';' or ':' or ',' or ' ')
                return ch == ' ' ? i : i + 1;
        }

        return limit;
    }

    private static bool IsDecimalPoint(string text, int index) =>
        index > 0 && index + 1 < text.Length
        && char.IsAsciiDigit(text[index - 1])
        && char.IsAsciiDigit(text[index + 1]);

    public static bool MatchesVisiblePosition(
        string? bookmarkChapterPath,
        int bookmarkFlowMode,
        int? bookmarkScrollPosition,
        string? currentChapterPath,
        int currentFlowMode,
        int currentScrollPosition,
        int tolerance)
    {
        if (string.IsNullOrWhiteSpace(bookmarkChapterPath)
            || string.IsNullOrWhiteSpace(currentChapterPath)
            || !ChapterPathsEqual(bookmarkChapterPath, currentChapterPath)
            || bookmarkFlowMode != currentFlowMode
            || bookmarkScrollPosition is not int savedPosition)
            return false;

        var distance = Math.Abs((long)savedPosition - currentScrollPosition);
        return distance <= Math.Max(0, tolerance);
    }

    private static bool ChapterPathsEqual(string left, string right)
    {
        if (string.Equals(left, right, StringComparison.OrdinalIgnoreCase)) return true;
        return TryGetPdfPage(left, out var leftPage)
            && TryGetPdfPage(right, out var rightPage)
            && leftPage == rightPage;
    }

    private static bool TryGetPdfPage(string path, out int page)
    {
        page = 0;
        if (!path.StartsWith("pdf:", StringComparison.OrdinalIgnoreCase)) return false;
        var value = path[4..];
        if (value.StartsWith("page:", StringComparison.OrdinalIgnoreCase))
            value = value[5..];
        return int.TryParse(value, out page) && page > 0;
    }
}
