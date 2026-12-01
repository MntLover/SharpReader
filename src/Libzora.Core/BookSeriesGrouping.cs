using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Libzora.Core;

/// <summary>
/// The metadata one shelf item exposes for series inference. Device books have
/// no explicit series column, so title and file-name markers are accepted too.
/// </summary>
public sealed record BookSeriesCandidate(
    string Id,
    string Title,
    string Authors,
    string? Series = null,
    double? SeriesIndex = null,
    IReadOnlyList<string>? FileTitles = null);

public sealed record BookSeriesMember(string Id, string Title, double? Index);

/// <summary>
/// A stackable series in shelf order. <see cref="Members"/> starts with the
/// front volume and then follows series position, matching how the iOS shelf
/// promotes the most recently opened volume.
/// </summary>
public sealed record BookSeriesStack(
    string Key,
    string Title,
    IReadOnlyList<BookSeriesMember> Members);

/// <summary>
/// Groups shelf items that belong to the same series. Explicit series metadata
/// wins over title/file-name volume markers; a bare trailing number is never
/// treated as a volume because it may be a year or edition.
/// </summary>
public static class BookSeriesGrouping
{
    // Require an explicit volume marker. CJK markers are escaped so the UI
    // string linter ignores the regex source.
    private static readonly Regex VolumePattern = new(
        "^(.+?)(?:[\\s._:\\-–—]*\\u7B2C\\s*([0-9]+(?:\\.[0-9]+)?)\\s*[\\u5377\\u518A\\u518C\\u90E8\\u96C6\\u8F91\\u8F2F\\u7BC7\\u8BDD\\u8A71](?:\\s*[:\\uFF1A\\-–—\\s]\\s*\\S.*)?|[\\s._:\\-–—]+(?:vol(?:ume)?\\.?|book|part)\\s*([0-9]+(?:\\.[0-9]+)?)(?:\\s*[:\\-–—\\s]\\s*\\S.*)?)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(250));

    private static readonly Regex ChineseNumeralVolumePattern = new(
        "^(.+?)(?:[\\s._:\\-–—]*\\u7B2C\\s*([\\u96F6\\u3007\\u4E00\\u4E8C\\u4E24\\u5169\\u4E09\\u56DB\\u4E94\\u516D\\u4E03\\u516B\\u4E5D\\u5341\\u767E]+)\\s*[\\u5377\\u518A\\u518C\\u90E8\\u96C6\\u8F91\\u8F2F\\u7BC7\\u8BDD\\u8A71](?:\\s*[:\\uFF1A\\-–—\\s]\\s*\\S.*)?|[\\s._:\\-–—\\u00B7\\(\\[\\uFF08\\u3010]+\\u5377\\s*([\\u96F6\\u3007\\u4E00\\u4E8C\\u4E24\\u5169\\u4E09\\u56DB\\u4E94\\u516D\\u4E03\\u516B\\u4E5D\\u5341\\u767E0-9]+)[\\)\\]\\uFF09\\u3011]*(?:\\s*[:\\uFF1A\\-–—\\s]\\s*\\S.*)?)$",
        RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(250));

    private static readonly Regex PositionalVolumePattern = new(
        "^(.+?)(?:[\\s._:\\-–—\\u00B7\\(\\[\\uFF08\\u3010]+([\\u4E0A\\u4E2D\\u4E0B])|[\\s._:\\-–—\\u00B7\\(\\[\\uFF08\\u3010]*([\\u4E0A\\u4E2D\\u4E0B][\\u90E8\\u518C\\u518A\\u5377\\u7BC7]|[\\u524D\\u540E\\u5F8C][\\u7BC7\\u7F16\\u7DE8]))[\\)\\]\\uFF09\\u3011]*$",
        RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(250));

    private static readonly Regex BracketedNumberPattern = new(
        "^(.+?)\\s*[\\(\\[\\uFF08\\u3010]\\s*([0-9]{1,3}(?:\\.[0-9]+)?)\\s*[\\)\\]\\uFF09\\u3011]$",
        RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(250));

    // Kindle shelves commonly name a volume "Series - 10 Volume title". The
    // number must be followed by a title, so a year/edition suffix such as
    // "2nd Edition" never matches. Device shelves already infer stacks from
    // this form; the computer library accepts it for exported volumes too.
    private static readonly Regex NumberedTitlePattern = new(
        "^(.+?)\\s+[-\\u2013\\u2014]\\s*([0-9]{1,3})\\s+\\S.*$",
        RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(250));

    private readonly record struct VolumeHint(string Name, double Index);

    private readonly record struct Candidate(
        BookSeriesCandidate Book,
        string Name,
        string NameKey,
        string AuthorKey,
        double? Index,
        bool Tagged);

    public static IReadOnlyList<BookSeriesStack> Stacks(IEnumerable<BookSeriesCandidate> books)
    {
        ArgumentNullException.ThrowIfNull(books);
        var candidates = new List<Candidate>();
        foreach (var book in books)
            if (Create(book) is { } candidate)
                candidates.Add(candidate);

        var explicitAuthors = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var candidate in candidates)
        {
            if (!candidate.Tagged) continue;
            if (!explicitAuthors.TryGetValue(candidate.NameKey, out var authors))
                explicitAuthors[candidate.NameKey] = authors = new HashSet<string>(StringComparer.Ordinal);
            authors.Add(candidate.AuthorKey);
        }

        var groups = new Dictionary<(string Name, string Authors), List<Candidate>>();
        foreach (var candidate in candidates)
        {
            // Explicit series metadata can describe a multi-author collection.
            // Author disambiguation is only for inference; an inferred volume
            // joins an explicit collection for a known author.
            var explicitSeries = candidate.Tagged
                || explicitAuthors.TryGetValue(candidate.NameKey, out var authors)
                    && authors.Contains(candidate.AuthorKey);
            var key = explicitSeries
                ? (candidate.NameKey, string.Empty)
                : (candidate.NameKey, candidate.AuthorKey);
            if (!groups.TryGetValue(key, out var group))
                groups[key] = group = [];
            group.Add(candidate);
        }

        var result = new List<BookSeriesStack>(groups.Count);
        foreach (var ((name, authors), group) in groups)
        {
            if (group.Count < 2) continue;
            var hasTag = group.Any(candidate => candidate.Tagged);
            var distinctIndices = group
                .Where(candidate => candidate.Index is not null)
                .Select(candidate => candidate.Index!.Value)
                .Distinct()
                .Count();
            if (!hasTag && distinctIndices <= 1) continue;

            var ordered = group
                .OrderBy(candidate => candidate.Index ?? double.PositiveInfinity)
                .ThenBy(candidate => candidate.Book.Title, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(candidate => candidate.Book.Id, StringComparer.Ordinal)
                .Select(candidate => new BookSeriesMember(
                    candidate.Book.Id,
                    candidate.Book.Title,
                    candidate.Index))
                .ToArray();
            var title = group
                .Where(candidate => candidate.Tagged)
                .Select(candidate => candidate.Name)
                .FirstOrDefault()
                ?? group[0].Name;
            result.Add(new BookSeriesStack($"{name}\u001f{authors}", title, ordered));
        }
        return result;
    }

    private static Candidate? Create(BookSeriesCandidate book)
    {
        var tag = (book.Series ?? string.Empty).Trim();
        var tagged = tag.Length > 0;
        var titleVolume = Volume(book.Title);

        VolumeHint? fileVolume = null;
        if (book.FileTitles is { Count: > 0 })
        {
            var volumes = new List<VolumeHint>();
            foreach (var fileTitle in book.FileTitles)
                if (Volume(fileTitle) is { } volume)
                    volumes.Add(volume);
            // Copies in several formats sometimes carry different names. Use
            // the file name only when every marked file agrees.
            if (volumes.Count > 0)
            {
                var first = volumes[0];
                var consistent = volumes.All(volume =>
                    volume.Index == first.Index
                    && Normalize(volume.Name) == Normalize(first.Name));
                if (consistent) fileVolume = first;
            }
        }

        var hint = titleVolume ?? fileVolume;
        var name = tagged ? tag : hint?.Name;
        if (string.IsNullOrWhiteSpace(name)) return null;

        var nameKey = Normalize(name);
        double? index = book.SeriesIndex is { } seriesIndex && double.IsFinite(seriesIndex)
            ? seriesIndex
            : hint is { } inferred && Normalize(inferred.Name) == nameKey
                ? inferred.Index
                : null;
        return new Candidate(book, name.Trim(), nameKey, Normalize(book.Authors), index, tagged);
    }

    public static bool TryInferVolume(string value, out string seriesName, out double index)
    {
        if (Volume(value) is { } hint)
        {
            seriesName = hint.Name;
            index = hint.Index;
            return true;
        }
        seriesName = string.Empty;
        index = 0;
        return false;
    }

    private static VolumeHint? Volume(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var title = value.Normalize(NormalizationForm.FormKC).Trim();
        var match = VolumePattern.Match(title);
        if (match.Success)
        {
            var name = TrimSeriesPrefix(match.Groups[1].Value);
            var number = match.Groups[2].Success
                ? match.Groups[2].Value
                : match.Groups[3].Value;
            if (name.Length > 0
                && double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var index)
                && double.IsFinite(index))
                return new VolumeHint(name, index);
        }

        var chineseMatch = ChineseNumeralVolumePattern.Match(title);
        if (chineseMatch.Success)
        {
            var name = TrimSeriesPrefix(chineseMatch.Groups[1].Value);
            var token = chineseMatch.Groups[2].Success
                ? chineseMatch.Groups[2].Value
                : chineseMatch.Groups[3].Value;
            if (name.Length > 0 && TryParseVolumeNumber(token, out var index))
                return new VolumeHint(name, index);
        }

        var numbered = NumberedTitlePattern.Match(title);
        if (numbered.Success)
        {
            var numberedName = TrimSeriesPrefix(numbered.Groups[1].Value);
            if (numberedName.Length > 0
                && double.TryParse(numbered.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var numberedIndex)
                && double.IsFinite(numberedIndex))
                return new VolumeHint(numberedName, numberedIndex);
        }

        var positional = PositionalVolumePattern.Match(title);
        if (positional.Success)
        {
            var name = TrimSeriesPrefix(positional.Groups[1].Value);
            var marker = positional.Groups[2].Success
                ? positional.Groups[2].Value
                : positional.Groups[3].Value;
            if (name.Length >= 2 && TryParsePositionalIndex(marker, out var posIndex))
                return new VolumeHint(name, posIndex);
        }

        var bracketed = BracketedNumberPattern.Match(title);
        if (bracketed.Success)
        {
            var name = TrimSeriesPrefix(bracketed.Groups[1].Value);
            if (name.Length > 0
                && double.TryParse(bracketed.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var bracketIndex)
                && double.IsFinite(bracketIndex)
                && bracketIndex > 0
                && bracketIndex <= 999)
                return new VolumeHint(name, bracketIndex);
        }

        return null;
    }

    private static string TrimSeriesPrefix(string prefix) =>
        prefix.Trim().TrimEnd('.', '_', ':', '-', '–', '—', '·', '(', '[', '（', '【').Trim();

    private static bool TryParsePositionalIndex(string marker, out double index)
    {
        if (string.IsNullOrEmpty(marker))
        {
            index = 0;
            return false;
        }
        switch (marker[0])
        {
            case '\u4E0A': // 上
            case '\u524D': // 前
                index = 1;
                return true;
            case '\u4E2D': // 中
                index = 2;
                return true;
            case '\u4E0B': // 下
            case '\u540E': // 后
            case '\u5F8C': // 後
                index = 3;
                return true;
            default:
                index = 0;
                return false;
        }
    }

    private static bool TryParseVolumeNumber(string token, out double value)
    {
        if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            && double.IsFinite(value))
            return true;

        return TryParseChineseNumber(token, out value);
    }

    private static bool TryParseChineseNumber(string text, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var total = 0;
        var current = 0;
        var hasDigit = false;
        foreach (var ch in text.Trim())
        {
            switch (ch)
            {
                case '\u96F6': // 零
                case '\u3007': // 〇
                    current = 0;
                    hasDigit = true;
                    break;
                case '\u4E00': current = 1; hasDigit = true; break; // 一
                case '\u4E8C':
                case '\u4E24':
                case '\u5169': current = 2; hasDigit = true; break; // 二 两 兩
                case '\u4E09': current = 3; hasDigit = true; break; // 三
                case '\u56DB': current = 4; hasDigit = true; break; // 四
                case '\u4E94': current = 5; hasDigit = true; break; // 五
                case '\u516D': current = 6; hasDigit = true; break; // 六
                case '\u4E03': current = 7; hasDigit = true; break; // 七
                case '\u516B': current = 8; hasDigit = true; break; // 八
                case '\u4E5D': current = 9; hasDigit = true; break; // 九
                case '\u5341': // 十
                    total += (current == 0 ? 1 : current) * 10;
                    current = 0;
                    hasDigit = true;
                    break;
                case '\u767E': // 百
                    if (current == 0) return false;
                    total += current * 100;
                    current = 0;
                    hasDigit = true;
                    break;
                default:
                    return false;
            }
        }

        if (!hasDigit) return false;
        var combined = total + current;
        if (combined <= 0 || combined > 999) return false;
        value = combined;
        return true;
    }

    public static string ExplicitSeriesKey(string seriesName) =>
        $"{Normalize(seriesName ?? string.Empty)}\u001f";

    private static string Normalize(string value)
    {
        var normalized = value.Normalize(NormalizationForm.FormKC).ToLowerInvariant();
        return string.Join(' ', normalized.Split(
            (char[]?)null,
            StringSplitOptions.RemoveEmptyEntries));
    }
}
