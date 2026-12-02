using Libzora.Layout;

namespace Libzora;

public sealed partial class NativeReaderHost
{
    /// <summary>Shared opening-window policy for foreground loading and paginated prewarming.</summary>
    private static int? ResolveInitialComposeStop(
        ChapterContent content,
        string? fragment,
        ViewportReadingAnchor? readingAnchor,
        int? composeTextOffset)
    {
        if (content.BodyText.Length <= InitialComposeAheadCharacters / 2) return null;
        var anchor = composeTextOffset
            ?? (readingAnchor?.TextOffset is >= 0 ? readingAnchor.TextOffset : (int?)null)
            ?? (string.IsNullOrWhiteSpace(fragment)
                ? (int?)null
                : content.FragmentTextOffsets.TryGetValue(NormalizeFragment(fragment), out var fragmentOffset)
                    ? fragmentOffset
                    : (int?)null)
            ?? 0;
        var stop = (long)Math.Max(0, anchor) + InitialComposeAheadCharacters;
        if (stop >= content.BodyText.Length) return null;
        return (int)Math.Max(1, stop);
    }

    /// <summary>Warms the resume chapter and one neighbor, never a whole book's layouts or pixels.</summary>
    public static void PrewarmChapterContent(IEnumerable<string> chapters, bool paragraphIndent, CancellationToken token,
        int preferredChapter = 0)
    {
        foreach (var path in OpeningChapterPaths(chapters.ToArray(), preferredChapter))
        {
            token.ThrowIfCancellationRequested();
            NativeReaderChapterContentCache.Shared.Load(path, paragraphIndent, null, token);
        }
    }

    internal static IEnumerable<string> OpeningChapterPaths(IReadOnlyList<string> chapters, int preferredChapter)
    {
        if (chapters.Count == 0) yield break;
        var index = Math.Clamp(preferredChapter, 0, chapters.Count - 1);
        yield return chapters[index];
        if (chapters.Count > 1)
            yield return chapters[index + 1 < chapters.Count ? index + 1 : index - 1];
    }
}
