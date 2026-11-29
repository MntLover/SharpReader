using Libzora.Core;

namespace Libzora.Infrastructure;

public sealed partial class KindleAnnotationSyncService
{
    /// <summary>Matches already-read rows using the shared exact-version book cache, without reading or writing the annotation database.</summary>
    public async Task<IReadOnlyList<KindleReadingMaterialMatch>> MatchReadingMaterialsAsync(
        KindleDevice device, IReadOnlyList<KindleBook> books, IKindleDeviceService kindle,
        IReadOnlyList<ReaderAnnotation> annotations, IReadOnlyList<ReaderBookmark> bookmarks,
        IReadOnlyList<KindleClipping> clippings, CancellationToken cancellationToken = default)
    {
        var result = new List<KindleReadingMaterialMatch>();
        if (clippings.Count == 0 || annotations.Count + bookmarks.Count == 0) return result;
        var localMatches = await _library.GetLibraryMatchRecordsAsync(cancellationToken);
        var pairs = BuildUnambiguousPairs(BookLibraryComparer.Compare(localMatches, books).Matches ?? []);
        var displayPairs = device.Profile.SupportsClippings ? KindleClippingsParser.PairForDisplay(clippings)
            : clippings.Select(clip => new KindleClippingsParser.DisplayPair(clip, clip.PairedNote)).ToArray();
        var notesByHighlight = displayPairs.GroupBy(pair => pair.Clipping.Id, StringComparer.Ordinal)
            .Where(group => group.Count() == 1).ToDictionary(group => group.Key,
                group => group.Single().PairedNote?.Content ?? string.Empty, StringComparer.Ordinal);
        var booksByPath = books.ToDictionary(book => NormalizeDevicePath(book.RelativePath), StringComparer.OrdinalIgnoreCase);
        foreach (var pair in pairs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var localAnnotations = annotations.Where(item => item.BookId == pair.LocalBookId).ToArray();
            var localBookmarks = bookmarks.Where(item => item.BookId == pair.LocalBookId).ToArray();
            if (localAnnotations.Length + localBookmarks.Length == 0
                || !booksByPath.TryGetValue(NormalizeDevicePath(pair.DeviceRelativePath), out var book)
                || !KindleAnnotationBookTextCache.IsSupported(book)) continue;
            var raw = (await _deviceBookText.ReadAsync(device, book, kindle, true, cancellationToken)).Text;
            if (raw is null) continue;
            var candidates = new List<KindleReadingMaterialMatch>();
            foreach (var clip in clippings.Where(clip => clip.SourceBook is { } identity && raw.Matches(identity)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (clip.StartPosition is not { } start) continue;
                if (clip.Type == KindleClippingType.Highlight && clip.EndPosition is { } end)
                {
                    var quote = raw.ExtractDeviceRange(start, end,
                        writtenByLibzora: clip.Id.Contains(":libzora.highlight.", StringComparison.Ordinal));
                    if (string.IsNullOrWhiteSpace(quote)) continue;
                    var matching = localAnnotations.Where(local => TextKey(local.SelectedText) == TextKey(quote)
                        && NotesEqual(local.Note, notesByHighlight.GetValueOrDefault(clip.Id) ?? string.Empty)
                        && (IsOwnedClipping(clip, "highlight", local.Id)
                            || raw.TryFindRange(local.SelectedText, local.Prefix, local.Suffix, out var localStart, out var localEnd)
                                && Math.Abs(localStart - start) <= 3
                                && Math.Abs(localEnd - raw.DeviceEndToExclusive(end)) <= 3)).ToArray();
                    if (matching.Length == 1)
                        candidates.Add(new(pair.LocalBookId, matching[0].Id, clip.Type, clip.Id));
                }
                else if (clip.Type == KindleClippingType.Bookmark
                    && raw.ExtractBookmarkAnchorAt(start, out _, out _, out _, out var canonical))
                {
                    var matching = localBookmarks.Where(local => IsOwnedClipping(clip, "bookmark", local.Id)
                        || TryMatchBookmarkPosition(raw, local, canonical)).ToArray();
                    if (matching.Length == 1)
                        candidates.Add(new(pair.LocalBookId, matching[0].Id, clip.Type, clip.Id));
                }
            }
            // A many-to-one correspondence is ambiguous, even if the excerpts look identical.
            var uniqueLocal = candidates.GroupBy(match => (match.Type, match.LocalRecordId))
                .Where(group => group.Count() == 1).Select(group => group.Single()).ToArray();
            result.AddRange(uniqueLocal.GroupBy(match => match.DeviceClippingId, StringComparer.Ordinal)
                .Where(group => group.Count() == 1).Select(group => group.Single()));
        }
        return result;
    }

    private static bool IsOwnedClipping(KindleClipping clip, string kind, Guid id) =>
        clip.Id.EndsWith(":libzora." + kind + "." + id.ToString("N"), StringComparison.Ordinal)
        || clip.Id.EndsWith(":kkindle." + kind + "." + id.ToString("N"), StringComparison.Ordinal);

    private static bool TryMatchBookmarkPosition(KindleRawBookText raw, ReaderBookmark bookmark, long canonical)
    {
        var position = ReaderContentPosition.Validate(bookmark.ContentPosition);
        if (bookmark.ContentPosition is not null && position is null || position?.ImageIndex is not null) return false;
        var anchored = !string.IsNullOrWhiteSpace(position?.AnchorQuote);
        var quote = anchored ? position!.AnchorQuote! : bookmark.Quote;
        return raw.TryFindBookmarkPosition(quote, anchored ? position!.AnchorPrefix : null,
            anchored ? position!.AnchorSuffix : null, out var localPosition) && localPosition == canonical;
    }
}
