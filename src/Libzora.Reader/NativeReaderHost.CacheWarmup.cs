namespace Libzora;

public sealed partial class NativeReaderHost
{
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
